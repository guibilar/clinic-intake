using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ClinicIntake.FormEngine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicIntake.Modules.Integrations;

/// <summary>Finds medications by a part of their name.</summary>
internal interface IMedicationSearch
{
    Task<MedicationMatches> SearchAsync(string query, ServiceTarget target, CancellationToken cancellationToken);
}

/// <param name="Results">Null when the service gave no answer in time.</param>
/// <param name="Reason">Why there is no answer: a fixed code.</param>
internal sealed record MedicationMatches(IReadOnlyList<LookupResult>? Results, string? Reason = null);

/// <summary>The RxNorm API of the US National Library of Medicine. Nothing outside this file knows its format.</summary>
internal sealed class RxNormSearch : IMedicationSearch, IDisposable
{
    private const int MaxResults = 10;

    /// <summary>One medication can appear several times, so we ask for more than we show.</summary>
    private const int MaxEntries = 60;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan MinimumForRetry = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan MaxPause = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(5);
    private static readonly CircuitSettings Circuit =
        new(MinimumCalls: 5, Period: TimeSpan.FromSeconds(10), Break: TimeSpan.FromSeconds(15));

    private readonly ExternalService _service;
    private readonly TokenBucketRateLimiter _limiter;
    private readonly TimeProvider _time;
    private readonly ILogger<IntegrationEvents> _logger;

    /// <summary>The provider asked us to wait until this time, in UTC ticks. Many requests read and write it.</summary>
    private long _pausedUntil;

    public RxNormSearch(
        IHttpClientFactory clients,
        IOptions<IntegrationsOptions> options,
        TimeProvider time,
        ILogger<IntegrationEvents> logger)
    {
        _service = new ExternalService(ServiceNames.MedicationSearch, Circuit, clients, time);
        _time = time;
        _logger = logger;
        _limiter = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = options.Value.MedicationSearchesPerSecond,
            TokensPerPeriod = options.Value.MedicationSearchesPerSecond,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
        });
    }

    public async Task<MedicationMatches> SearchAsync(
        string query, ServiceTarget target, CancellationToken cancellationToken)
    {
        var start = _time.GetTimestamp();
        for (var isRetry = false; ; isRetry = true)
        {
            // A played failure goes to the simulator, so it uses nothing of what the provider allows.
            if (!target.IsDisturbed)
            {
                if (_time.GetUtcNow().UtcTicks < Interlocked.Read(ref _pausedUntil))
                {
                    return new MedicationMatches(null, "rate_limited");
                }
                using var permit = _limiter.AttemptAcquire();
                if (!permit.IsAcquired)
                {
                    return new MedicationMatches(null, "over_budget");
                }
            }
            var reply = await _service.SendAsync(
                () => new HttpRequestMessage(HttpMethod.Get, new Uri(
                    $"approximateTerm.json?term={Uri.EscapeDataString(query)}&maxEntries={MaxEntries}", UriKind.Relative)),
                target,
                Budget - _time.GetElapsedTime(start),
                cancellationToken);
            if (reply.IsOk)
            {
                return Read(reply.Body);
            }
            // The provider documents both codes for too many requests.
            if (reply.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden)
            {
                if (!target.IsDisturbed)
                {
                    var pause = reply.RetryAfter ?? DefaultPause;
                    Interlocked.Exchange(
                        ref _pausedUntil, (_time.GetUtcNow() + (pause < MaxPause ? pause : MaxPause)).UtcTicks);
                }
                return new MedicationMatches(null, "rate_limited");
            }
            var hasTime = Budget - _time.GetElapsedTime(start) >= MinimumForRetry;
            if (isRetry || !reply.IsTransient || !hasTime)
            {
                if (!reply.IsTransient && !reply.IsCircuitOpen && !target.IsDisturbed)
                {
                    _logger.UnexpectedLookupReply(reply.Code);
                }
                return new MedicationMatches(null, reply.Code);
            }
        }
    }

    private MedicationMatches Read(string body)
    {
        try
        {
            var candidates = JsonSerializer.Deserialize<ApproximateMatch>(body)?.Group?.Candidates ?? [];
            // The best match comes first. The same code comes once for each vocabulary that has it, sometimes without
            // a name. The name of RxNorm itself is the one that people know.
            var results = candidates
                .Where(candidate => candidate.Code is not null)
                .GroupBy(candidate => candidate.Code!)
                .Select(group => group
                    .OrderByDescending(candidate => candidate.Source == "RXNORM")
                    .Select(candidate => new Coding
                    {
                        System = LookupSource.RxNormSystem,
                        Code = group.Key,
                        Display = candidate.Name,
                    })
                    .FirstOrDefault(LookupSource.IsResult))
                .OfType<Coding>()
                .Take(MaxResults)
                .Select(coding => new LookupResult(coding.System!, coding.Code, coding.Display!));
            return new MedicationMatches([.. results]);
        }
        catch (JsonException)
        {
            _logger.UnexpectedLookupReply("invalid_response");
            return new MedicationMatches(null, "invalid_response");
        }
    }

    public void Dispose()
    {
        _service.Dispose();
        _limiter.Dispose();
    }

    private sealed record ApproximateMatch([property: JsonPropertyName("approximateGroup")] ApproximateGroup? Group);

    private sealed record ApproximateGroup(
        [property: JsonPropertyName("candidate")] IReadOnlyList<Candidate>? Candidates);

    private sealed record Candidate(
        [property: JsonPropertyName("rxcui")] string? Code, [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("source")] string? Source);
}
