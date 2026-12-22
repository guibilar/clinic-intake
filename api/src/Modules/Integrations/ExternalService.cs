using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Polly;
using Polly.CircuitBreaker;

namespace ClinicIntake.Modules.Integrations;

/// <summary>What a service answered, or why there is no answer.</summary>
/// <param name="Code">A fixed word, such as "ok", "timeout", or "http_503". It is safe for logs and metrics.</param>
/// <param name="Body">Only for a successful call.</param>
/// <param name="RetryAfter">How long the service, or the open circuit, wants us to wait.</param>
internal sealed record Reply(
    string Code, HttpStatusCode? Status = null, string Body = "", Uri? Location = null, TimeSpan? RetryAfter = null)
{
    public const string Ok = "ok";
    public const string Timeout = "timeout";
    public const string Network = "network";
    public const string CircuitOpen = "circuit_open";

    public bool IsOk => Code == Ok;
    public bool IsCircuitOpen => Code == CircuitOpen;

    /// <summary>The service is ill, so the same call can work later. A full service (429) is not ill.</summary>
    public bool IsTransient =>
        Code is Timeout or Network || Status is HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError;
}

/// <param name="MinimumCalls">Fewer calls in the period never open the circuit.</param>
/// <param name="Period">The time in which the failures count.</param>
/// <param name="Break">How long no call goes out. Then one call tests the service.</param>
internal sealed record CircuitSettings(int MinimumCalls, TimeSpan Period, TimeSpan Break);

/// <summary>
/// Calls one external service. It never throws for a failure of that service, and it measures each call. While half of
/// the calls fail, its circuit opens and calls end at once, so a dead service costs no time and gets time to recover.
/// </summary>
internal sealed class ExternalService(
    string name, CircuitSettings settings, IHttpClientFactory clients, TimeProvider time) : IDisposable
{
    private const string ModeHeader = "Simulator-Mode";
    private const string WorkspaceHeader = "Simulator-Workspace";

    /// <summary>One circuit for each workspace and mode, so that a visitor of the demo disturbs nobody else.</summary>
    private readonly MemoryCache _circuits = new(new MemoryCacheOptions());

    /// <param name="createRequest">Runs only when the circuit is closed. The address is relative to the target.</param>
    /// <param name="target">From <see cref="ServiceTargets"/>.</param>
    /// <param name="timeout">For the call with its body.</param>
    /// <param name="cancellationToken">
    /// The caller gives up. This throws, unlike a timeout. The call itself goes on until its limit, because a stopped call
    /// says nothing about the service: the circuit would count it as a success and never see that the service is dead.
    /// </param>
    public Task<Reply> SendAsync(
        Func<HttpRequestMessage> createRequest, ServiceTarget target, TimeSpan timeout, CancellationToken cancellationToken) =>
        SendAsync(createRequest, target, timeout).WaitAsync(cancellationToken);

    private async Task<Reply> SendAsync(Func<HttpRequestMessage> createRequest, ServiceTarget target, TimeSpan timeout)
    {
        var start = time.GetTimestamp();
        using var activity = IntegrationTelemetry.Source.StartActivity($"{name}.call", ActivityKind.Client);
        Reply reply;
        try
        {
            reply = await CircuitOf(target).ExecuteAsync(
                async _ => await CallAsync(createRequest, target, timeout));
        }
        catch (BrokenCircuitException exception)
        {
            reply = new Reply(Reply.CircuitOpen, RetryAfter: exception.RetryAfter ?? settings.Break);
        }
        activity?.SetTag("integration.service", name);
        activity?.SetTag("integration.outcome", reply.Code);
        IntegrationTelemetry.Called(name, reply.Code, target.IsDisturbed, time.GetElapsedTime(start));
        return reply;
    }

    private ResiliencePipeline<Reply> CircuitOf(ServiceTarget target)
    {
        var key = (target.WorkspaceId, target.Mode);
        return _circuits.GetOrCreate(key, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromHours(1);
            entry.RegisterPostEvictionCallback((_, _, _, _) => IntegrationTelemetry.CircuitClosed(name, key));
            return new ResiliencePipelineBuilder<Reply> { TimeProvider = time }
                .AddCircuitBreaker(new CircuitBreakerStrategyOptions<Reply>
                {
                    ShouldHandle = arguments => ValueTask.FromResult(arguments.Outcome.Result is { IsTransient: true }),
                    FailureRatio = 0.5,
                    MinimumThroughput = settings.MinimumCalls,
                    SamplingDuration = settings.Period,
                    BreakDuration = settings.Break,
                    OnOpened = _ =>
                    {
                        if (!target.IsDisturbed)
                        {
                            IntegrationTelemetry.CircuitOpened(name, key);
                        }
                        return ValueTask.CompletedTask;
                    },
                    OnClosed = _ =>
                    {
                        IntegrationTelemetry.CircuitClosed(name, key);
                        return ValueTask.CompletedTask;
                    },
                })
                .Build();
        })!;
    }

    private async Task<Reply> CallAsync(
        Func<HttpRequestMessage> createRequest, ServiceTarget target, TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout, time);
        using var request = createRequest();
        request.RequestUri = new Uri(target.Url, request.RequestUri!);
        if (target.WorkspaceId is { } workspaceId)
        {
            request.Headers.Add(ModeHeader, target.Mode);
            request.Headers.Add(WorkspaceHeader, workspaceId.ToString());
        }
        try
        {
            using var client = clients.CreateClient(name);
            // With the body, so the limit also covers a service that starts to answer and then stops.
            using var response = await client.SendAsync(request, limit.Token);
            var status = response.StatusCode;
            var retryAfter = response.Headers.RetryAfter is { } wait
                ? wait.Delta ?? wait.Date - time.GetUtcNow()
                : null;
            return response.IsSuccessStatusCode
                ? new Reply(Reply.Ok, status, await response.Content.ReadAsStringAsync(limit.Token), response.Headers.Location)
                : new Reply(string.Create(CultureInfo.InvariantCulture, $"http_{(int)status}"), status, RetryAfter: retryAfter);
        }
        catch (OperationCanceledException)
        {
            return new Reply(Reply.Timeout);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
        {
            // The last one is for a body in an unknown encoding.
            return new Reply(Reply.Network);
        }
    }

    public void Dispose() => _circuits.Dispose();
}
