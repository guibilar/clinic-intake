using System.Diagnostics.Metrics;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using ClinicIntake.Modules.Access;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace ClinicIntake.Host.Telemetry;

/// <summary>What a browser reports about one page. Codes, routes, and numbers only, never a text of an error.</summary>
/// <param name="Version">Of the client.</param>
/// <param name="Route">The template of the address, such as "/intake/:step".</param>
/// <param name="Errors">At most 20.</param>
/// <param name="Vitals">At most 3.</param>
public sealed record ClientReport(
    string Version, string Route, IReadOnlyList<ClientError> Errors, IReadOnlyList<ClientVital> Vitals);

/// <param name="Code">"uncaught", "save_failed", or "unknown_type".</param>
/// <param name="ComponentType">Only for an unknown type: the type in the definition.</param>
/// <param name="TraceId">Of the API response that caused the error.</param>
public sealed record ClientError(string Code, string? ComponentType = null, string? TraceId = null);

/// <param name="Name">"LCP", "INP", or "CLS".</param>
/// <param name="Value">In milliseconds, but CLS has no unit.</param>
public sealed record ClientVital(string Name, double Value);

/// <summary>
/// Anybody can call this without a session, so nothing in it is trusted: each field has a fixed list or a narrow
/// pattern, and a report that breaks one is refused as a whole.
/// </summary>
internal static partial class ClientReports
{
    private const int MaxErrors = 20;
    private const int MaxVitals = 3;
    private const int MaxBytes = 8 * 1024;

    /// <summary>The pages of the client. Another address becomes "other", so a caller cannot create metric series.</summary>
    private static readonly HashSet<string> Routes = new(StringComparer.Ordinal)
    {
        "/", "/intake/:step", "/admin", "/admin/forms/:id", "/admin/sections/:id", "/admin/integrations", "/admin/audit",
        "/clinic", "/clinic/responses/:id", "/diagnostics", "/as/:role",
    };
    private const string OtherRoute = "other";
    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal)
    {
        "uncaught", "save_failed", "unknown_type",
    };

    private static readonly Meter Meter = new("ClinicIntake.Client");
    private static readonly Counter<long> Errors = Meter.CreateCounter<long>("client.errors");
    private static readonly Dictionary<string, (Histogram<double> Metric, double Divisor, double Max)> Vitals = new()
    {
        ["LCP"] = (Create("client.vitals.lcp", "s", [0.5, 1, 1.5, 2, 2.5, 4, 6, 10]), 1000, 600_000),
        ["INP"] = (Create("client.vitals.inp", "s", [0.025, 0.05, 0.1, 0.2, 0.3, 0.5, 1, 2]), 1000, 600_000),
        ["CLS"] = (Create("client.vitals.cls", null, [0.01, 0.025, 0.05, 0.1, 0.15, 0.25, 0.5, 1]), 1, 100),
    };

    private static Histogram<double> Create(string name, string? unit, IReadOnlyList<double> buckets) =>
        Meter.CreateHistogram(name, unit, advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = buckets });

    public static void AddClientReports(this IServiceCollection services) => services.AddSingleton(
        _ => new ClientReportLimit(new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = 100,
            TokensPerPeriod = 50,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
        })));

    public static void MapClientReports(this WebApplication app)
    {
        app.Lifetime.ApplicationStarted.Register(StartAtZero);
        app.MapPost("/api/client-errors", Receive)
            .WithName("reportClientErrors")
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(MaxBytes), WorkspaceOptional.Instance)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Every series starts at zero. A counter that appears with the value 1 shows no increase, and the alert for the
    /// first unknown type would miss it.
    /// </summary>
    private static void StartAtZero()
    {
        foreach (var code in Codes)
        {
            foreach (var route in Routes.Append(OtherRoute))
            {
                Errors.Add(0, new("code", code), new("route", route));
            }
        }
    }

    private static Results<NoContent, ProblemHttpResult> Receive(
        ClientReport report, ClientReportLimit limit, HttpContext context, ILogger<ClientReport> logger)
    {
        using var permit = limit.Limiter.AttemptAcquire();
        if (!permit.IsAcquired)
        {
            context.Response.Headers.RetryAfter = "1";
            return Problems.Of(StatusCodes.Status429TooManyRequests, "too_many_requests");
        }
        if (!IsValid(report))
        {
            return Problems.Of(StatusCodes.Status400BadRequest, "malformed_request");
        }
        var route = Routes.Contains(report.Route) ? report.Route : OtherRoute;
        foreach (var error in report.Errors)
        {
            Errors.Add(1, new("code", error.Code), new("route", route));
            logger.ClientFailed(error.Code, route, report.Version, error.ComponentType, error.TraceId);
        }
        foreach (var vital in report.Vitals)
        {
            var (metric, divisor, _) = Vitals[vital.Name];
            metric.Record(vital.Value / divisor, new KeyValuePair<string, object?>("route", route));
        }
        return TypedResults.NoContent();
    }

    private static bool IsValid(ClientReport report) =>
        VersionPattern().IsMatch(report.Version)
        && report.Errors.Count <= MaxErrors
        && report.Vitals.Count <= MaxVitals
        && report.Errors.All(error => error is not null
            && Codes.Contains(error.Code)
            && (error.ComponentType is null || TypePattern().IsMatch(error.ComponentType))
            && (error.TraceId is null || TracePattern().IsMatch(error.TraceId)))
        && report.Vitals.All(vital => vital is not null
            && Vitals.TryGetValue(vital.Name, out var known) && vital.Value >= 0 && vital.Value <= known.Max);

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,40}\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[a-z][A-Za-z-]{0,39}\z")]
    private static partial Regex TypePattern();

    [GeneratedRegex(@"^[0-9a-f]{32}\z")]
    private static partial Regex TracePattern();

    [LoggerMessage(
        EventName = "client.error",
        Level = LogLevel.Warning,
        Message = "A browser reported {ErrorCode} on {Route}, client {ClientVersion}, type {ComponentType}, trace {ClientTraceId}")]
    private static partial void ClientFailed(
        this ILogger logger, string errorCode, string route, string clientVersion, string? componentType,
        string? clientTraceId);
}

/// <summary>For this instance. A page that fails in a loop, or a visitor with bad intentions, cannot fill the logs.</summary>
internal sealed record ClientReportLimit(RateLimiter Limiter) : IDisposable
{
    public void Dispose() => Limiter.Dispose();
}
