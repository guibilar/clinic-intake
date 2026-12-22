using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

public sealed class LookupTests(DatabaseFixture database)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The cache is for all workspaces, so each test needs its own text.</summary>
    private static string NewQuery() => $"test {Guid.NewGuid():N}";

    private static string Candidates(params string[] candidates) =>
        $$$"""{"approximateGroup":{"inputTerm":null,"candidate":[{{{string.Join(',', candidates)}}}]}}""";

    private static readonly string OneResult = Candidates("""{"rxcui":"1191","rxaui":"1","score":"9","rank":"1","name":"aspirin"}""");

    [Fact]
    public async Task A_patient_finds_a_medication_without_a_session()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);

        var found = await SearchAsync(api, "  Metformin   20 ");

        Assert.True((bool)found["available"]!);
        var result = Assert.Single(found["results"]!.AsArray())!;
        Assert.Equal("http://www.nlm.nih.gov/research/umls/rxnorm", (string?)result["system"]);
        Assert.Equal("metformin 20 MG Oral Tablet", (string?)result["display"]);
        Assert.Matches("^[0-9]+$", (string?)result["code"]);
    }

    /// <summary>What the service sends: repeated codes, candidates without a name, and perhaps things we do not expect.</summary>
    [Fact]
    public async Task Only_usable_candidates_are_results()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, Candidates(
            """{"rxcui":"1"}""", """{"rxcui":"2","name":"ZWEI","source":"GS"}""", """{"rxcui":"2","name":"Two","source":"RXNORM"}""",
            """{"rxcui":"","name":"No code"}""", """{"name":"No code"}""", """{"rxcui":"3x","name":"Bad code"}""",
            $$"""{"rxcui":"4","name":"{{new string('n', 301)}}"}""", """{"rxcui":"5","name":"  "}""",
            """{"rxcui":"6","name":"Six"}""")));

        var found = await SearchAsync(api, NewQuery());

        Assert.Equal(["2 Two", "6 Six"], found["results"]!.AsArray().Select(row => $"{row!["code"]} {row["display"]}"));
    }

    [Theory]
    [InlineData("""{"approximateGroup":{"inputTerm":null}}""")]
    [InlineData("""{"approximateGroup":{"candidate":null}}""")]
    [InlineData("{}")]
    public async Task No_candidate_is_an_empty_result_and_not_a_failure(string body)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, body));
        var query = NewQuery();

        var found = await SearchAsync(api, query);
        await SearchAsync(api, query);

        Assert.True((bool)found["available"]!);
        Assert.Empty(found["results"]!.AsArray());
        Assert.Single(services.Requests);
        // Perhaps the text is not a medication but something private.
        Assert.Equal(0L, await database.SqlAsync($"SELECT count(*) FROM integrations.lookup_cache WHERE query = '{query}'"));
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("  a  ")]
    [InlineData("123456789012345678901234567890123456789012345678901234567890123456789012345678901")]
    [InlineData("asp%00irin")]
    public async Task A_text_of_a_wrong_length_is_refused(string query)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);

        var response = await api.CreateClient().GetAsync($"/api/lookups/medications?q={query}", Cancel);

        Assert.Equal((HttpStatusCode.BadRequest, "malformed_request"), (response.StatusCode, await CodeAsync(response)));
        Assert.Empty(services.Requests);
    }

    /// <summary>The flow of the patient goes on in each case, and no case takes longer than two seconds.</summary>
    [Theory]
    [InlineData(503, "", 2)]
    [InlineData(400, "", 1)]
    [InlineData(404, "", 1)]
    [InlineData(429, "", 1)]
    [InlineData(403, "", 1)]
    [InlineData(302, "", 1)]
    [InlineData(200, "<html>", 1)]
    [InlineData(200, "[]", 1)]
    [InlineData(200, "", 1)]
    [InlineData(200, """{"approximateGroup":{"candidate":[{"rxcui":5}]}}""", 1)]
    [InlineData(0, "network", 2)]
    [InlineData(0, "hang", 1)]
    public async Task A_failure_of_the_service_gives_the_fallback(int status, string body, int calls)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = async (_, token) =>
        {
            if (body == "hang")
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            return status == 0 ? throw new HttpRequestException("refused") : ServiceStub.Reply((HttpStatusCode)status, body);
        };
        var start = TimeProvider.System.GetTimestamp();

        var found = await SearchAsync(api, NewQuery());

        Assert.False((bool)found["available"]!);
        Assert.Empty(found["results"]!.AsArray());
        Assert.Equal(calls, services.Requests.Count);
        Assert.InRange(TimeProvider.System.GetElapsedTime(start), TimeSpan.Zero, TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task One_failure_is_hidden_by_a_second_call()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = (_, _) => Task.FromResult(services.Requests.Count == 1
            ? ServiceStub.Reply(HttpStatusCode.BadGateway)
            : ServiceStub.Reply(HttpStatusCode.OK, OneResult));

        Assert.Single((await SearchAsync(api, NewQuery()))["results"]!.AsArray());
    }

    [Fact]
    public async Task A_dead_service_is_no_longer_called_and_gets_a_test_call_later()
    {
        var time = new MovedTime();
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services, time);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.ServiceUnavailable));

        for (var i = 0; i < 10; i++)
        {
            Assert.False((bool)(await SearchAsync(api, NewQuery()))["available"]!);
        }
        Assert.Equal(5, services.Requests.Count);

        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));
        Assert.False((bool)(await SearchAsync(api, NewQuery()))["available"]!);
        time.Move(TimeSpan.FromSeconds(16));
        Assert.True((bool)(await SearchAsync(api, NewQuery()))["available"]!);
        Assert.True((bool)(await SearchAsync(api, NewQuery()))["available"]!);
    }

    /// <summary>The browser stops a search with each new letter. That says nothing good about the service.</summary>
    [Fact]
    public async Task Searches_that_patients_stop_do_not_hide_a_dead_service()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await api.CreateClient().GetAsync("/health/live", Cancel);
        services.Answer = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        };
        await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
            stop.CancelAfter(300);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.CreateClient().GetAsync(
                $"/api/lookups/medications?q={Uri.EscapeDataString(NewQuery())}", stop.Token));
        }));
        await Task.Delay(TimeSpan.FromSeconds(1.7), Cancel);
        var calls = services.Requests.Count;

        Assert.False((bool)(await SearchAsync(api, NewQuery()))["available"]!);

        Assert.Equal(calls, services.Requests.Count);
    }

    [Fact]
    public async Task A_played_failure_does_not_use_the_budget_of_the_provider()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services, searchesPerSecond: 1);
        var admin = await StaffClient.SignedInAsync(api);
        const string Path = "/api/admin/integrations/medication-search/simulator-mode";
        await admin.SendAsync(HttpMethod.Put, Path, new JsonObject { ["mode"] = "failing" });
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SearchAsync(api, NewQuery())));
        await database.SqlAsync("UPDATE integrations.simulator_mode SET mode = 'normal' WHERE service = 'medication-search'");
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));

        Assert.True((bool)(await SearchAsync(api, NewQuery()))["available"]!);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_service_that_asks_for_a_pause_gets_it(HttpStatusCode status)
    {
        var time = new MovedTime();
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services, time);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(status, retryAfter: TimeSpan.FromSeconds(30)));
        await SearchAsync(api, NewQuery());
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));

        time.Move(TimeSpan.FromSeconds(29));
        Assert.False((bool)(await SearchAsync(api, NewQuery()))["available"]!);
        Assert.Single(services.Requests);
        time.Move(TimeSpan.FromSeconds(2));
        Assert.True((bool)(await SearchAsync(api, NewQuery()))["available"]!);
    }

    [Fact]
    public async Task The_budget_of_the_provider_is_never_exceeded()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services, searchesPerSecond: 3);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));
        // The first request starts the host, so the 20 come at the same time.
        await api.CreateClient().GetAsync("/health/live", Cancel);

        var found = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => SearchAsync(api, NewQuery())));

        Assert.InRange(services.Requests.Count, 3, 9);
        Assert.Equal(services.Requests.Count, found.Count(result => (bool)result["available"]!));
    }

    [Fact]
    public async Task A_known_text_needs_no_call_also_on_another_instance_until_it_is_a_day_old()
    {
        var time = new MovedTime();
        await using var services = await ServiceStub.StartAsync();
        await using var first = await ApiAsync(services, time);
        await using var second = await ApiAsync(services, time);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));
        var query = NewQuery();

        await SearchAsync(first, query);
        await SearchAsync(first, query.ToUpperInvariant());
        var shared = await SearchAsync(second, $" {query} ");

        Assert.Equal("aspirin", (string?)Assert.Single(shared["results"]!.AsArray())!["display"]);
        Assert.Single(services.Requests);

        time.Move(TimeSpan.FromHours(25));
        await using var later = await ApiAsync(services, time);
        await SearchAsync(later, query);
        Assert.Equal(2, services.Requests.Count);
    }

    /// <summary>The cache is for all workspaces, but a failure that an admin plays is only for one.</summary>
    [Theory]
    [InlineData("failing")]
    [InlineData("rejecting")]
    [InlineData("slow")]
    public async Task A_played_failure_changes_only_its_own_workspace(string mode)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await using var other = await ApiAsync(services);
        Assert.True((bool)(await SearchAsync(api, "metformin"))["available"]!);
        var admin = await StaffClient.SignedInAsync(api);
        const string Path = "/api/admin/integrations/medication-search/simulator-mode";

        await admin.SendAsync(HttpMethod.Put, Path, new JsonObject { ["mode"] = mode });

        Assert.False((bool)(await SearchAsync(api, "metformin"))["available"]!);
        Assert.True((bool)(await SearchAsync(other, "metformin"))["available"]!);
        await admin.SendAsync(HttpMethod.Put, Path, new JsonObject { ["mode"] = "normal" });
        Assert.True((bool)(await SearchAsync(api, "lisinopril"))["available"]!);
    }

    /// <summary>A real service gets the text and nothing else.</summary>
    [Fact]
    public async Task The_real_service_gets_no_information_about_the_clinic_or_the_visit()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services, hasSimulator: false);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.OK, OneResult));
        var query = NewQuery();

        await SearchAsync(api, query);

        var request = Assert.Single(services.Requests);
        Assert.Empty(request.Headers);
        Assert.Equal(
            $"http://services.test/REST/approximateTerm.json?term={Uri.EscapeDataString(query)}&maxEntries=60",
            request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Without_a_configured_service_the_patient_gets_the_fallback()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        Assert.False((bool)(await SearchAsync(api, "aspirin"))["available"]!);
    }

    /// <summary>The text is patient input. Even a failure must not write it anywhere.</summary>
    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(503)]
    [InlineData(0)]
    public async Task The_search_text_is_in_no_log_trace_or_metric(int status)
    {
        const string Marker = "marker5e1a";
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = (request, _) => status == 0
            ? throw new HttpRequestException($"no route to {request.RequestUri}")
            : Task.FromResult(ServiceStub.Reply((HttpStatusCode)status, status == 200 ? OneResult : Marker));

        await SearchAsync(api, $"{Marker} {NewQuery()}");
        await api.CreateClient().GetAsync($"/api/lookups/medications?q={Marker}{new string('x', 90)}", Cancel);
        await ApiTests.WaitUntilAsync(() => api.Spans.ToArray().Count(span => span.DisplayName.Contains("lookups")) == 2);
        api.Services.GetRequiredService<MeterProvider>().ForceFlush();

        var telemetry = string.Join('\n', ApiTests.TelemetryText(api)
            .Concat(api.Metrics.ToArray().SelectMany(IntakeTests.MetricText)));
        Assert.Contains("medication-search.call", telemetry, StringComparison.Ordinal);
        Assert.Contains("integration.requests outcome=", telemetry, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, telemetry, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<ApiFactory> ApiAsync(
        ServiceStub services, TimeProvider? time = null, bool hasSimulator = true, int searchesPerSecond = 1000) =>
        services.Api(database, await database.CreateWorkspaceAsync(), time, hasSimulator, searchesPerSecond);

    private static async Task<JsonNode> SearchAsync(ApiFactory api, string query)
    {
        var response = await api.CreateClient().GetAsync(
            $"/api/lookups/medications?q={Uri.EscapeDataString(query)}", Cancel);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }
}

/// <summary>The real time, moved forward.</summary>
internal sealed class MovedTime : TimeProvider
{
    private TimeSpan _offset;

    public void Move(TimeSpan offset) => _offset += offset;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    public override long GetTimestamp() => base.GetTimestamp() + (long)(_offset.TotalSeconds * TimestampFrequency);
}
