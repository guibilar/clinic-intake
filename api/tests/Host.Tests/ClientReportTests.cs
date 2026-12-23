using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;

namespace ClinicIntake.Host.Tests;

public sealed class ClientReportTests(DatabaseFixture database)
{
    private const string Trace = "0af7651916cd43dd8448eb211c80319c";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_report_becomes_a_log_entry_and_metrics()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        var response = await SendAsync(api, $$"""
            {"version":"AB12CD34","route":"/intake/:step",
             "errors":[{"code":"unknown_type","componentType":"attachment"},{"code":"save_failed","traceId":"{{Trace}}"}],
             "vitals":[{"name":"LCP","value":1200},{"name":"CLS","value":0.02}]}
            """);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        api.Services.GetRequiredService<MeterProvider>().ForceFlush();
        var telemetry = string.Join('\n', ApiTests.TelemetryText(api)
            .Concat(api.Metrics.ToArray().SelectMany(IntakeTests.MetricText)));
        Assert.Contains("client.errors code=unknown_type route=/intake/:step", telemetry, StringComparison.Ordinal);
        Assert.Contains("client.vitals.lcp route=/intake/:step", telemetry, StringComparison.Ordinal);
        Assert.Contains(api.Logs.ToArray(), log => log.EventId.Name == "client.error"
            && log.Attributes!.Any(field => field.Key == "ClientTraceId" && Equals(field.Value, Trace)));
        Assert.Contains(api.Logs.ToArray(), log => log.EventId.Name == "client.error"
            && log.Attributes!.Any(field => field.Key == "ComponentType" && Equals(field.Value, "attachment")));
    }

    /// <summary>Nothing that a caller invents can reach a log or create a metric series.</summary>
    [Theory]
    [InlineData("""{"version":"my name is Kim","route":"/","errors":[],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[{"code":"marker"}],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[{"code":"uncaught","message":"marker"}],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[{"code":"unknown_type","componentType":"my marker"}],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[{"code":"uncaught","traceId":"marker"}],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[null],"vitals":[]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[],"vitals":[{"name":"marker","value":1}]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[],"vitals":[{"name":"LCP","value":-1}]}""")]
    [InlineData("""{"version":"1","route":"/","errors":[],"vitals":[{"name":"LCP","value":1e300}]}""")]
    [InlineData("""{"version":"1","route":"/"}""")]
    [InlineData("[]")]
    public async Task A_report_with_something_else_is_refused(string body)
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(api, body)).StatusCode);

        Assert.DoesNotContain(api.Logs.ToArray(), log => log.EventId.Name == "client.error");
    }

    [Fact]
    public async Task An_unknown_route_has_no_metric_series_of_its_own()
    {
        await using var api = new ApiFactory(database.AppConnectionString);

        await SendAsync(api, """{"version":"1","route":"/marker","errors":[{"code":"uncaught"}],"vitals":[]}""");

        api.Services.GetRequiredService<MeterProvider>().ForceFlush();
        var telemetry = string.Join('\n', ApiTests.TelemetryText(api)
            .Concat(api.Metrics.ToArray().SelectMany(IntakeTests.MetricText)));
        Assert.Contains("client.errors code=uncaught route=other", telemetry, StringComparison.Ordinal);
        Assert.DoesNotContain("marker", telemetry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_many_reports_are_refused()
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        const string Body = """{"version":"1","route":"/","errors":[],"vitals":[]}""";

        var replies = await Task.WhenAll(Enumerable.Range(0, 400).Select(_ => SendAsync(api, Body)));

        var refused = replies.Where(reply => reply.StatusCode == HttpStatusCode.TooManyRequests).ToList();
        Assert.InRange(refused.Count, 1, 300);
        Assert.NotNull(refused[0].Headers.RetryAfter);
    }

    private static Task<HttpResponseMessage> SendAsync(ApiFactory api, string body) => api.CreateClient().PostAsync(
        "/api/client-errors", new StringContent(body, Encoding.UTF8, "application/json"), Cancel);
}
