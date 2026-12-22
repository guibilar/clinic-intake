using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicIntake.Host.Errors;
using ClinicIntake.Modules.Access;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ClinicIntake.Host.Tests;

public sealed class ApiTests(DatabaseFixture database)
{
    private const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Database=clinic;Username=x;Password=x;Timeout=1";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Workspace_is_read_from_the_database()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        var workspace = await api.CreateClient().GetFromJsonAsync<WorkspaceResponse>("/api/workspace", Cancel);

        Assert.Equal("Harbor Clinic", workspace?.Name);
    }

    [Fact]
    public async Task An_error_id_finds_its_log_and_trace_and_leaks_no_detail()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        var response = await api.CreateClient().PostAsync("/api/diagnostics/error", content: null, Cancel);
        var body = await response.Content.ReadAsStringAsync(Cancel);
        var problem = JsonDocument.Parse(body).RootElement;
        var traceId = problem.GetProperty("traceId").GetString();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("unexpected_error", problem.GetProperty("code").GetString());

        var log = Assert.Single(api.Logs, entry => entry.EventId.Name == "request.failed");
        Assert.Equal(traceId, log.TraceId.ToHexString());
        Assert.Contains(log.Attributes!, field =>
            field.Key == "exception.type" && Equals(field.Value, typeof(InvalidOperationException).FullName));

        // The server ends the request span just after the client has the response.
        await WaitUntilAsync(() => api.Spans.ToArray().Any(span => span.TraceId.ToHexString() == traceId));

        var telemetry = string.Join('\n', TelemetryText(api));
        Assert.DoesNotContain(Diagnostics.SecretDetail, body);
        Assert.DoesNotContain(Diagnostics.SecretDetail, telemetry);
    }

    [Fact]
    public async Task A_client_that_asks_for_html_gets_the_same_problem_and_one_log_entry()
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add("Accept", "text/html");

        var response = await client.PostAsync("/api/diagnostics/error", content: null, Cancel);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);

        Assert.Equal("unexpected_error", problem.GetProperty("code").GetString());
        Assert.Single(api.Logs, entry => entry.Exception is not null || entry.LogLevel == LogLevel.Error);
    }

    [Fact]
    public async Task A_database_failure_is_logged_once()
    {
        await using var api = new ApiFactory(UnreachableDatabase);

        var response = await api.CreateClient().GetAsync("/api/workspace", Cancel);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("request.failed", Assert.Single(api.Logs, entry => entry.LogLevel == LogLevel.Error).EventId.Name);
    }

    [Theory]
    [InlineData("cross-site", HttpStatusCode.Forbidden)]
    [InlineData("same-site", HttpStatusCode.Forbidden)]
    [InlineData("same-origin", HttpStatusCode.InternalServerError)]
    public async Task A_change_from_another_site_is_refused(string site, HttpStatusCode expected)
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", site);

        var response = await client.PostAsync("/api/diagnostics/error", content: null, Cancel);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Responses_are_not_stored()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        var response = await api.CreateClient().GetAsync("/api/workspace", Cancel);

        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Diagnostics_do_not_exist_when_they_are_off()
    {
        await using var api = new ApiFactory(database.AppConnectionString, diagnostics: false);

        var response = await api.CreateClient().PostAsync("/api/diagnostics/error", content: null, Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_path_is_a_problem_with_a_code_and_a_trace_id()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        var response = await api.CreateClient().GetAsync("/api/nothing", Cancel);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", problem.GetProperty("code").GetString());
        Assert.Equal(32, problem.GetProperty("traceId").GetString()?.Length);
    }

    [Fact]
    public async Task Health_is_ready_with_a_database()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync("/health/ready", Cancel)).StatusCode);
    }

    [Fact]
    public async Task Health_is_live_but_not_ready_without_a_database()
    {
        await using var api = new ApiFactory(UnreachableDatabase);
        var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready", Cancel)).StatusCode);
    }

    [Fact]
    public async Task The_application_role_cannot_change_the_schema()
    {
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Cancel);
        await using var command = new NpgsqlCommand("CREATE TABLE access.intruder (id int)", connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Cancel));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    /// <summary>All text in the exported logs and traces.</summary>
    internal static IEnumerable<string?> TelemetryText(ApiFactory api) =>
        api.Logs.ToArray().SelectMany(entry => (entry.Attributes ?? []).Select(field => field.ToString())
            .Append(entry.Body).Append(entry.FormattedMessage).Append(entry.Exception?.ToString())
            .Append(entry.EventId.Name))
        .Concat(api.Spans.ToArray().SelectMany(span => span.TagObjects.Select(tag => tag.ToString())
            .Append(span.DisplayName).Append(span.StatusDescription)
            .Concat(span.Events.SelectMany(item => item.Tags.Select(tag => tag.ToString())))));

    internal static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(20, Cancel);
        }
    }
}
