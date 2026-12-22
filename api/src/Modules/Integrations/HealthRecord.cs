using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClinicIntake.FormEngine;

namespace ClinicIntake.Modules.Integrations;

/// <summary>The system that gets each submitted response.</summary>
internal interface IHealthRecord
{
    Task<DeliveryResult> SendAsync(
        Guid responseId, JsonObject resource, ServiceTarget target, CancellationToken cancellationToken);
}

internal enum DeliveryOutcome
{
    Delivered,

    /// <summary>The same request can work later.</summary>
    Retry,

    /// <summary>The same request will fail again.</summary>
    Rejected,

    /// <summary>Nothing was sent, so this is not an attempt.</summary>
    Postponed,
}

/// <param name="Code">A fixed code for logs, metrics, and the admin.</param>
/// <param name="ExternalId">The ID that the system gave to the resource.</param>
/// <param name="RetryAfter">The shortest time until the next attempt.</param>
internal sealed record DeliveryResult(
    DeliveryOutcome Outcome, string Code, string? ExternalId = null, TimeSpan? RetryAfter = null);

/// <summary>A server that speaks FHIR R4.</summary>
internal sealed partial class FhirHealthRecord(IHttpClientFactory clients, TimeProvider time) : IHealthRecord, IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly CircuitSettings Circuit =
        new(MinimumCalls: 5, Period: TimeSpan.FromMinutes(1), Break: TimeSpan.FromSeconds(30));

    private readonly ExternalService _service = new(ServiceNames.HealthRecord, Circuit, clients, time);

    public async Task<DeliveryResult> SendAsync(
        Guid responseId, JsonObject resource, ServiceTarget target, CancellationToken cancellationToken)
    {
        var json = resource.ToJsonString();
        var reply = await _service.SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Post, new Uri("QuestionnaireResponse", UriKind.Relative))
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/fhir+json"),
                };
                // A conditional create: if the server has the resource already, it creates no second one.
                request.Headers.Add("If-None-Exist", $"identifier={FhirResponse.IdentifierSystem}|{responseId}");
                return request;
            },
            target,
            Timeout,
            cancellationToken);
        return reply switch
        {
            { IsCircuitOpen: true } => new(DeliveryOutcome.Postponed, reply.Code, RetryAfter: reply.RetryAfter),
            { IsOk: true } => IdOf(reply) is { } id
                ? new(DeliveryOutcome.Delivered, reply.Code, id)
                : new(DeliveryOutcome.Retry, "invalid_response"),
            _ when reply.IsTransient || reply.Status == HttpStatusCode.TooManyRequests =>
                new(DeliveryOutcome.Retry, reply.Code, RetryAfter: reply.RetryAfter),
            _ => new(DeliveryOutcome.Rejected, reply.Code),
        };
    }

    /// <summary>From the address of the new resource, or else from the resource itself.</summary>
    private static string? IdOf(Reply reply)
    {
        if (LocationPattern().Match(reply.Location?.OriginalString ?? "") is { Success: true } match)
        {
            return match.Groups["id"].Value;
        }
        try
        {
            var id = (JsonNode.Parse(reply.Body) as JsonObject)?["id"] is JsonValue value
                && value.TryGetValue<string>(out var text) ? text : null;
            return id is not null && IdPattern().IsMatch(id) ? id : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Dispose() => _service.Dispose();

    [GeneratedRegex(@"(^|/)QuestionnaireResponse/(?<id>[A-Za-z0-9.-]{1,64})(/_history/[A-Za-z0-9.-]{1,64})?\z")]
    private static partial Regex LocationPattern();

    [GeneratedRegex(@"^[A-Za-z0-9.-]{1,64}\z")]
    private static partial Regex IdPattern();
}
