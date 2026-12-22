using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using ClinicIntake.Modules.Integrations;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using static ClinicIntake.Host.Tests.PatientClient;

namespace ClinicIntake.Host.Tests;

/// <summary>A worker takes the deliveries of all workspaces, so these tests have their own database.</summary>
public sealed class DeliveryDatabase : DatabaseFixture;

public sealed class DeliveryTests(DeliveryDatabase database) : IClassFixture<DeliveryDatabase>, IAsyncLifetime
{
    private const string Form = "Dermatology intake";
    private const string Marker = "marker-3b77-must-not-leak";
    private const string Deliveries = "/api/admin/deliveries";
    private const string ModePath = "/api/admin/integrations/health-record/simulator-mode";

    private const string Answers = $$$"""
        [
          {"linkId":"about-you","item":[{"linkId":"birth-date","answer":[{"valueDate":"1980-02-29"}]}]},
          {"linkId":"skin-problem","item":[
            {"linkId":"problem-type","answer":[{"valueCoding":{"code":"rash"}}]},
            {"linkId":"body-areas","answer":[{"valueCoding":{"code":"face"}}]}]},
          {"linkId":"history","item":[
            {"linkId":"family-skin-cancer","answer":[{"valueBoolean":false}]},
            {"linkId":"history-notes","answer":[{"valueString":"{{{Marker}}}"}]}]},
          {"linkId":"medications","item":[
            {"linkId":"takes-medication","answer":[{"valueBoolean":true}]},
            {"linkId":"medication-names","answer":[
              {"valueCoding":{"system":"http://www.nlm.nih.gov/research/umls/rxnorm","code":"1191","display":"aspirin"}},
              {"valueString":"A cream from my aunt"}]},
            {"linkId":"has-allergy","answer":[{"valueBoolean":false}]}]}
        ]
        """;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        await database.SqlAsync("DELETE FROM integrations.delivery; DELETE FROM integrations.simulator_mode");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_submission_reaches_the_health_record_once()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        JsonNode? sent = null;
        services.Answer = async (request, token) =>
        {
            sent = JsonNode.Parse(await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("application/fhir+json", request.Content.Headers.ContentType!.MediaType);
            var response = ServiceStub.Reply(HttpStatusCode.Created);
            response.Headers.Location = new Uri("http://services.test/fhir/QuestionnaireResponse/abc-1/_history/1");
            return response;
        };
        await SubmitAsync(api);
        var admin = await StaffClient.SignedInAsync(api);
        Assert.Equal("pending", (string?)(await OnlyAsync(admin))["status"]);

        Assert.Equal(1, await SendDueAsync(api));
        Assert.Equal(0, await SendDueAsync(api));

        var row = await OnlyAsync(admin);
        Assert.Equal(("delivered", 1, "abc-1"), ((string?)row["status"], (int)row["attempts"]!, (string?)row["externalId"]));
        Assert.NotNull(row["deliveredAt"]);
        Assert.Null(row["nextAttemptAt"]);
        Assert.Null(row["lastErrorCode"]);
        // The health record gets the same resource that a clinician can export.
        var clinician = await StaffClient.SignedInAsync(api, "clinician");
        var export = await clinician.ReadAsync($"/api/clinic/responses/{row["responseId"]}/fhir");
        Assert.True(JsonNode.DeepEquals(export, sent), $"{sent}");
        Assert.Contains("\"code\":\"1191\"", sent!.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("A cream from my aunt", sent.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal((string?)row["responseId"], (string?)sent["identifier"]!["value"]);
    }

    [Fact]
    public async Task A_failing_service_stops_no_submission_and_gets_the_response_when_it_works_again()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        var admin = await StaffClient.SignedInAsync(api);
        await SetModeAsync(admin, "failing");
        await SubmitAsync(api);

        await SendDueAsync(api);

        var row = await OnlyAsync(admin);
        Assert.Equal(("pending", 1, "http_503"), ((string?)row["status"], (int)row["attempts"]!, (string?)row["lastErrorCode"]));
        Assert.InRange(row["nextAttemptAt"]!.GetValue<DateTimeOffset>() - DateTimeOffset.UtcNow,
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(12));
        Assert.Equal(0, await SendDueAsync(api));

        await SetModeAsync(admin, "normal");
        await MakeDueAsync();
        await SendDueAsync(api);

        Assert.Equal("delivered", (string?)(await OnlyAsync(admin))["status"]);
        Assert.Equal((1, 1), await RecordAsync(api, services, row));
    }

    /// <summary>The worst moment: the health record has the response, but the worker stops before it writes that.</summary>
    [Fact]
    public async Task A_crash_after_the_call_creates_no_second_record()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        await SendDueAsync(api);
        var admin = await StaffClient.SignedInAsync(api);
        var first = await OnlyAsync(admin);
        await database.SqlAsync("""
            UPDATE integrations.delivery SET status = 'sending', lease_id = gen_random_uuid(), external_id = NULL,
                delivered_at = NULL, next_attempt_at = now() + interval '1 minute'
            """);

        // The lease protects the other worker while it can still be alive.
        Assert.Equal(0, await SendDueAsync(api));
        await MakeDueAsync();
        Assert.Equal(1, await SendDueAsync(api));

        var row = await OnlyAsync(admin);
        Assert.Equal(("delivered", 2), ((string?)row["status"], (int)row["attempts"]!));
        Assert.Equal((string?)first["externalId"], (string?)row["externalId"]);
        Assert.Equal((1, 2), await RecordAsync(api, services, row));
    }

    [Fact]
    public async Task A_worker_that_lost_its_lease_cannot_write_its_result()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        services.Answer = async (_, _) =>
        {
            await database.SqlAsync("UPDATE integrations.delivery SET lease_id = gen_random_uuid()");
            return ServiceStub.Reply(HttpStatusCode.BadRequest);
        };

        await SendDueAsync(api);

        Assert.Equal("sending", (string?)(await OnlyAsync(await StaffClient.SignedInAsync(api)))["status"]);
    }

    [Fact]
    public async Task Several_workers_send_each_response_once()
    {
        await using var services = await ServiceStub.StartAsync();
        var workspace = await database.CreateWorkspaceAsync();
        await using var api = services.Api(database, workspace);
        await using var other = services.Api(database, workspace);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SubmitAsync(api)));
        await database.SqlAsync("""
            INSERT INTO integrations.delivery
                (id, workspace_id, response_id, slug, version, status, attempts, next_attempt_at, created_at)
            SELECT gen_random_uuid(), workspace_id, gen_random_uuid(), slug, version, status, 0, now(), now()
            FROM integrations.delivery, generate_series(1, 4)
            """);

        var counts = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => SendDueAsync(index % 2 == 0 ? api : other)));

        Assert.Equal(30, counts.Sum());
        Assert.Equal(30L, await database.SqlAsync("SELECT count(*) FROM integrations.delivery WHERE attempts = 1"));
        // The 24 others have no response, so nothing is sent for them, and they wait for their next attempt.
        Assert.Equal(6, services.Requests.Count);
        Assert.Equal(24L, await database.SqlAsync(
            "SELECT count(*) FROM integrations.delivery WHERE status = 'pending' AND last_error_code = 'unexpected_error'"));
    }

    [Theory]
    [InlineData(400, "needs-attention")]
    [InlineData(401, "needs-attention")]
    [InlineData(422, "needs-attention")]
    [InlineData(301, "needs-attention")]
    [InlineData(408, "pending")]
    [InlineData(429, "pending")]
    [InlineData(500, "pending")]
    [InlineData(504, "pending")]
    [InlineData(201, "pending")]
    [InlineData(0, "pending")]
    public async Task A_refusal_needs_a_person_and_a_failure_only_time(int status, string expected)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        services.Answer = (_, _) => status == 0
            ? throw new HttpRequestException("refused")
            : Task.FromResult(ServiceStub.Reply((HttpStatusCode)status, """{"id":7}"""));

        await SendDueAsync(api);

        var row = await OnlyAsync(await StaffClient.SignedInAsync(api));
        Assert.Equal((expected, 1), ((string?)row["status"], (int)row["attempts"]!));
        Assert.Equal(
            status switch { 0 => "network", 201 => "invalid_response", _ => $"http_{status}" },
            (string?)row["lastErrorCode"]);
    }

    [Theory]
    [InlineData(300, 300)]
    [InlineData(1_000_000, 4 * 3600)]
    [InlineData(-50, 10)]
    public async Task The_service_can_ask_for_more_time_but_not_for_ever(int askedSeconds, int expectedSeconds)
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        services.Answer = (_, _) =>
        {
            var response = ServiceStub.Reply(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(DateTimeOffset.UtcNow.AddSeconds(askedSeconds));
            return Task.FromResult(response);
        };

        await SendDueAsync(api);

        var next = (await OnlyAsync(await StaffClient.SignedInAsync(api)))["nextAttemptAt"]!.GetValue<DateTimeOffset>();
        Assert.InRange((next - DateTimeOffset.UtcNow).TotalSeconds, expectedSeconds - 5, expectedSeconds * 1.2);
    }

    [Fact]
    public async Task After_the_last_attempt_a_person_must_look_and_can_start_again()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.TooManyRequests));
        var admin = await StaffClient.SignedInAsync(api);
        for (var attempt = 1; attempt <= 9; attempt++)
        {
            Assert.Equal("pending", (string?)(await OnlyAsync(admin))["status"]);
            await MakeDueAsync();
            await SendDueAsync(api);
        }
        var row = await OnlyAsync(admin);
        Assert.Equal(("needs-attention", 9), ((string?)row["status"], (int)row["attempts"]!));
        Assert.Equal(0, await SendDueAsync(api));
        var state = await admin.ReadAsync("/api/admin/integrations");
        Assert.Equal((0, 1), ((int)state["waitingDeliveries"]!, (int)state["failedDeliveries"]!));

        services.Answer = null;
        var path = $"{Deliveries}/{row["id"]}/retry";
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(HttpMethod.Post, path, null)).StatusCode);
        var again = await admin.SendAsync(HttpMethod.Post, path, null);
        Assert.Equal((HttpStatusCode.Conflict, "delivery_not_failed"), (again.StatusCode, await CodeAsync(again)));
        await SendDueAsync(api);

        row = await OnlyAsync(admin);
        Assert.Equal(("delivered", 1), ((string?)row["status"], (int)row["attempts"]!));
        var entry = (await admin.ReadAsync("/api/admin/audit"))["items"]![0]!;
        Assert.Equal(
            ("delivery.retried", (string?)row["responseId"], "Demo admin"),
            ((string?)entry["action"], (string?)entry["targetId"], (string?)entry["staffName"]));
    }

    [Fact]
    public async Task A_delivery_that_never_ends_an_attempt_needs_attention_too()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await SubmitAsync(api);
        await database.SqlAsync("UPDATE integrations.delivery SET status = 'sending', attempts = 9, next_attempt_at = now()");

        await SendDueAsync(api);

        var row = await OnlyAsync(await StaffClient.SignedInAsync(api));
        Assert.Equal(("needs-attention", "interrupted"), ((string?)row["status"], (string?)row["lastErrorCode"]));
        Assert.Empty(services.Requests);
    }

    /// <summary>A dead service must not use up the attempts of the deliveries that wait for it.</summary>
    [Fact]
    public async Task An_open_circuit_costs_no_attempt()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        services.Answer = (_, _) => Task.FromResult(ServiceStub.Reply(HttpStatusCode.ServiceUnavailable));
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SubmitAsync(api)));
        await SendDueAsync(api);
        await SubmitAsync(api);

        await SendDueAsync(api);

        Assert.Equal(5, services.Requests.Count);
        var row = (await StaffAsync(api))["items"]![0]!;
        Assert.Equal(("pending", 0, null), ((string?)row["status"], (int)row["attempts"]!, (string?)row["lastErrorCode"]));
        Assert.InRange((row["nextAttemptAt"]!.GetValue<DateTimeOffset>() - DateTimeOffset.UtcNow).TotalSeconds, 20, 37);
    }

    /// <summary>After a long outage, the next attempt can be hours away. An admin who ends the outage wants to see it.</summary>
    [Fact]
    public async Task The_end_of_a_played_failure_sends_the_waiting_deliveries_at_once()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await using var other = await ApiAsync(services);
        var admin = await StaffClient.SignedInAsync(api);
        await SetModeAsync(admin, "failing");
        await SubmitAsync(api);
        await SubmitAsync(other);
        await SendDueAsync(api);
        await database.SqlAsync(
            "UPDATE integrations.delivery SET status = 'pending', next_attempt_at = now() + interval '4 hours'");

        await SetModeAsync(admin, "normal");

        Assert.Equal(1, await SendDueAsync(api));
        Assert.Equal("delivered", (string?)(await OnlyAsync(admin))["status"]);
    }

    [Fact]
    public async Task A_broken_measurement_stops_no_delivery()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var setUp = await ApiAsync(services);
        await SubmitAsync(setUp);
        // Without a simulator, only the measurement reads this column.
        await database.SqlAsync("ALTER TABLE integrations.simulator_mode RENAME COLUMN service TO service_gone");
        try
        {
            await using var api = services.Api(
                database, await database.CreateWorkspaceAsync(), sendsDeliveries: true, hasSimulator: false);
            await api.CreateClient().GetAsync("/health/live", Cancel);
            await ApiTests.WaitUntilAsync(() => api.Logs.ToArray().Any(log => log.EventId.Name == "delivery.worker_failed"));
            await ApiTests.WaitUntilAsync(() => api.Logs.ToArray().Any(log => log.EventId.Name == "delivery.delivered"));
        }
        finally
        {
            await database.SqlAsync("ALTER TABLE integrations.simulator_mode RENAME COLUMN service_gone TO service");
        }
    }

    [Fact]
    public async Task A_rejected_submission_leaves_no_delivery()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        var patient = new PatientClient(api.CreateClient());
        await patient.StartAsync(Form);
        await patient.SaveAsync("[]");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await patient.SubmitAsync()).StatusCode);
        await patient.SaveAsync(Answers);

        // Two at the same time, and then one more: still one submission and so one delivery.
        await Task.WhenAll(patient.SubmitAsync(), patient.SubmitAsync());
        await patient.SubmitAsync();

        Assert.Equal(1L, await database.SqlAsync("SELECT count(*) FROM integrations.delivery"));
    }

    /// <summary>Without its delivery, a submission must fail, because nobody would ever send it.</summary>
    [Fact]
    public async Task A_submission_and_its_delivery_exist_together_or_not_at_all()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        var patient = new PatientClient(api.CreateClient());
        await patient.StartAsync(Form);
        await patient.SaveAsync(Answers);
        await database.SqlAsync("ALTER TABLE integrations.delivery RENAME TO moved");
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await patient.SubmitAsync()).StatusCode);
        }
        finally
        {
            await database.SqlAsync("ALTER TABLE integrations.moved RENAME TO delivery");
        }
        Assert.Null((await JsonAsync(await patient.GetAsync()))["submittedAt"]);

        Assert.Equal(HttpStatusCode.OK, (await patient.SubmitAsync()).StatusCode);
        Assert.Equal(1L, await database.SqlAsync("SELECT count(*) FROM integrations.delivery"));
    }

    [Fact]
    public async Task Only_an_admin_of_the_clinic_sees_and_retries_deliveries()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await using var other = await ApiAsync(services);
        await SubmitAsync(api);
        var id = (await OnlyAsync(await StaffClient.SignedInAsync(api)))["id"];
        await database.SqlAsync("UPDATE integrations.delivery SET status = 'needs-attention'");
        var stranger = await StaffClient.SignedInAsync(other);
        var clinician = await StaffClient.SignedInAsync(api, "clinician");

        Assert.Empty((await stranger.ReadAsync(Deliveries))["items"]!.AsArray());
        Assert.Equal(0, (int)(await stranger.ReadAsync("/api/admin/integrations"))["failedDeliveries"]!);
        var steal = await stranger.SendAsync(HttpMethod.Post, $"{Deliveries}/{id}/retry", null);
        Assert.Equal(HttpStatusCode.NotFound, steal.StatusCode);
        foreach (var path in new[] { Deliveries, "/api/admin/integrations" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await clinician.GetAsync(path)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(path, Cancel)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await SetModeAsync(clinician, "failing")).StatusCode);
    }

    [Fact]
    public async Task The_list_has_pages_and_a_filter()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        for (var i = 0; i < 5; i++)
        {
            await SubmitAsync(api);
        }
        await database.SqlAsync("""
            UPDATE integrations.delivery SET status = 'delivered' WHERE id = (SELECT id FROM integrations.delivery LIMIT 1)
            """);
        var admin = await StaffClient.SignedInAsync(api);

        var first = await admin.ReadAsync($"{Deliveries}?limit=3");
        var second = await admin.ReadAsync($"{Deliveries}?limit=3&cursor={first["next"]}");

        Assert.Equal((3, 2), (first["items"]!.AsArray().Count, second["items"]!.AsArray().Count));
        Assert.Null(second["next"]);
        Assert.Equal(5, first["items"]!.AsArray().Concat(second["items"]!.AsArray()).Select(row => $"{row!["id"]}").Distinct().Count());
        Assert.Equal(4, (await admin.ReadAsync($"{Deliveries}?status=pending"))["items"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Deliveries}?status=lost")).StatusCode);
    }

    [Fact]
    public async Task A_mode_needs_a_known_service_a_known_mode_and_a_simulator()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = await ApiAsync(services);
        await using var real = services.Api(database, await database.CreateWorkspaceAsync(), hasSimulator: false);
        var admin = await StaffClient.SignedInAsync(api);

        Assert.Equal(HttpStatusCode.NoContent, (await SetModeAsync(admin, "slow")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetModeAsync(admin, "broken")).StatusCode);
        var unknown = await admin.SendAsync(
            HttpMethod.Put, "/api/admin/integrations/printer/simulator-mode", new JsonObject { ["mode"] = "slow" });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(
            ["medication-search normal", "health-record slow"],
            (await admin.ReadAsync("/api/admin/integrations"))["services"]!.AsArray()
                .Select(service => $"{service!["name"]} {service["simulatorMode"]}"));

        var owner = await StaffClient.SignedInAsync(real);
        Assert.Equal(HttpStatusCode.NotFound, (await SetModeAsync(owner, "slow")).StatusCode);
        Assert.All(
            (await owner.ReadAsync("/api/admin/integrations"))["services"]!.AsArray(),
            service => Assert.Null(service!["simulatorMode"]));
    }

    [Fact]
    public async Task The_worker_sends_without_help_and_leaves_no_answer_in_the_telemetry()
    {
        await using var services = await ServiceStub.StartAsync();
        await using var api = services.Api(database, await database.CreateWorkspaceAsync(), sendsDeliveries: true);
        services.Answer = (_, _) => throw new HttpRequestException(Marker);
        await SubmitAsync(api);
        await ApiTests.WaitUntilAsync(() => api.Logs.ToArray().Any(log => log.EventId.Name == "delivery.attempt_failed"));
        services.Answer = null;
        await MakeDueAsync();
        await ApiTests.WaitUntilAsync(() => api.Logs.ToArray().Any(log => log.EventId.Name == "delivery.delivered"));
        await ApiTests.WaitUntilAsync(() => api.Spans.ToArray().Count(span => span.DisplayName == "delivery.send") == 2);
        api.Services.GetRequiredService<MeterProvider>().ForceFlush();

        var submission = api.Spans.ToArray().Single(span => span.DisplayName.Contains("submit"));
        Assert.All(
            api.Spans.ToArray().Where(span => span.DisplayName == "delivery.send"),
            span => Assert.Equal(submission.TraceId, Assert.Single(span.Links).Context.TraceId));
        var telemetry = string.Join('\n', ApiTests.TelemetryText(api)
            .Concat(api.Metrics.ToArray().SelectMany(IntakeTests.MetricText)));
        Assert.Contains("delivery.attempts outcome=ok", telemetry, StringComparison.Ordinal);
        Assert.Contains("delivery.pending", telemetry, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, telemetry, StringComparison.Ordinal);
    }

    private async Task<ApiFactory> ApiAsync(ServiceStub services) =>
        services.Api(database, await database.CreateWorkspaceAsync());

    private static async Task SubmitAsync(ApiFactory api)
    {
        var patient = new PatientClient(api.CreateClient());
        Assert.Equal(HttpStatusCode.Created, (await patient.StartAsync(Form)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await patient.SaveAsync(Answers)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await patient.SubmitAsync()).StatusCode);
    }

    private static Task<int> SendDueAsync(ApiFactory api) =>
        api.Services.GetRequiredService<DeliveryWorker>().SendDueAsync(Cancel);

    /// <summary>Instead of a wait of up to four hours.</summary>
    private Task<object?> MakeDueAsync() =>
        database.SqlAsync("UPDATE integrations.delivery SET next_attempt_at = now() - interval '1 second'");

    private static Task<HttpResponseMessage> SetModeAsync(StaffClient staff, string mode) =>
        staff.SendAsync(HttpMethod.Put, ModePath, new JsonObject { ["mode"] = mode });

    private static async Task<JsonNode> StaffAsync(ApiFactory api) =>
        await (await StaffClient.SignedInAsync(api)).ReadAsync(Deliveries);

    private static async Task<JsonNode> OnlyAsync(StaffClient admin) =>
        Assert.Single((await admin.ReadAsync(Deliveries))["items"]!.AsArray())!;

    /// <summary>How many records the simulator has for a response, and how many requests it got.</summary>
    private static async Task<(int Records, int Requests)> RecordAsync(
        ApiFactory api, ServiceStub services, JsonNode delivery)
    {
        services.Answer = null;
        using var client = api.Services.GetRequiredService<IHttpClientFactory>().CreateClient("health-record");
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "http://services.test/fhir/QuestionnaireResponse?identifier=" +
            $"https://example.org/clinic-intake/responses|{delivery["responseId"]}");
        request.Headers.Add("Simulator-Workspace",
            $"{api.Services.GetRequiredService<Modules.Access.ICurrentWorkspace>().Id}");
        var response = await client.SendAsync(request, Cancel);
        return ((int)(await JsonAsync(response))["total"]!, int.Parse(
            response.Headers.GetValues("Simulator-Requests").Single(), System.Globalization.CultureInfo.InvariantCulture));
    }
}
