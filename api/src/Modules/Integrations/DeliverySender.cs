using System.Diagnostics;
using System.Text.Json.Nodes;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Integrations.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicIntake.Modules.Integrations;

/// <summary>Adds a delivery in the transaction of a submission.</summary>
public interface IDeliveryOutbox
{
    /// <summary>So the submission and its delivery exist together, or neither of them does.</summary>
    /// <param name="database">The database context that holds the transaction.</param>
    /// <param name="responseId">The submitted response.</param>
    /// <param name="slug">Of the form.</param>
    /// <param name="version">Of the form.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    Task AddAsync(DbContext database, Guid responseId, string slug, int version, CancellationToken cancellationToken);
}

/// <summary>Gives the content of a delivery. The module that owns the responses implements it.</summary>
public interface IDeliveryContent
{
    /// <summary>A FHIR R4 QuestionnaireResponse. A submitted response never changes, so each call gives the same one.</summary>
    Task<JsonObject> ReadAsync(Guid workspaceId, Guid responseId, CancellationToken cancellationToken);
}

internal sealed class DeliveryOutbox(ICurrentWorkspace workspace, TimeProvider time) : IDeliveryOutbox
{
    public Task AddAsync(
        DbContext database, Guid responseId, string slug, int version, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A delivery needs the transaction of its submission.");
        }
        var now = time.GetUtcNow();
        // SQL, because the context of this module has its own connection and so its own transaction.
        return database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO integrations.delivery
                (id, workspace_id, response_id, slug, version, status, attempts, next_attempt_at, created_at, trace_parent)
            VALUES ({Guid.CreateVersion7()}, {workspace.Id}, {responseId}, {slug}, {version}, {DeliveryStatus.Pending},
                0, {now}, {now}, {Activity.Current?.Id})
            """,
            cancellationToken);
    }
}

/// <summary>Takes due deliveries and sends them. Several instances can do this at the same time.</summary>
internal sealed class DeliverySender(
    IntegrationsDbContext database,
    ServiceTargets targets,
    IHealthRecord healthRecord,
    IDeliveryContent content,
    TimeProvider time,
    ILogger<IntegrationEvents> logger)
{
    /// <summary>Longer than an attempt, so that no other worker takes a delivery that is still on its way.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan MaxPostponement = TimeSpan.FromHours(4);

    /// <summary>The time after each failed attempt. After the last one, a person must look.</summary>
    public static readonly IReadOnlyList<TimeSpan> Waits =
    [
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10),
        TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4),
    ];

    /// <summary>
    /// The lease is committed before the call, so no transaction waits for the other system. If this process stops now,
    /// the lease ends and another worker continues. "Materialized" makes PostgreSQL pick the rows once; without it, a
    /// query plan can run the inner query again and take more than the limit.
    /// </summary>
    public Task<List<Delivery>> ClaimAsync(int count, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return database.Deliveries.FromSql(
            $"""
            WITH due AS MATERIALIZED (
                SELECT id FROM integrations.delivery
                WHERE status IN ('pending', 'sending') AND next_attempt_at <= {now}
                ORDER BY next_attempt_at LIMIT {count} FOR UPDATE SKIP LOCKED)
            UPDATE integrations.delivery
            SET status = {DeliveryStatus.Sending}, attempts = attempts + 1, next_attempt_at = {now + Lease},
                lease_id = gen_random_uuid()
            WHERE id IN (SELECT id FROM due)
            RETURNING *
            """).AsNoTracking().ToListAsync(cancellationToken);
    }

    public async Task SendAsync(Delivery delivery, CancellationToken cancellationToken)
    {
        // Not a child of the submission, because its trace ended long ago. The link connects the two.
        ActivityLink[] links = ActivityContext.TryParse(delivery.TraceParent, null, out var submission)
            ? [new ActivityLink(submission)]
            : [];
        using var activity = IntegrationTelemetry.Source.StartActivity(
            "delivery.send", ActivityKind.Internal, parentContext: default, links: links);

        var target = await targets.FindAsync(ServiceNames.HealthRecord, delivery.WorkspaceId, cancellationToken);
        DeliveryResult result;
        if (target is null)
        {
            result = new DeliveryResult(DeliveryOutcome.Postponed, "not_configured", RetryAfter: TimeSpan.FromMinutes(1));
        }
        else if (delivery.Attempts > Waits.Count + 1)
        {
            // The last attempt ended without a result, for example because its worker stopped.
            result = new DeliveryResult(DeliveryOutcome.Rejected, "interrupted");
        }
        else
        {
            result = await TrySendAsync(delivery, target, cancellationToken);
        }
        activity?.SetTag("delivery.outcome", result.Code);
        await FinishAsync(delivery, result, target?.IsDisturbed == true, cancellationToken);
    }

    private async Task<DeliveryResult> TrySendAsync(
        Delivery delivery, ServiceTarget target, CancellationToken cancellationToken)
    {
        try
        {
            var resource = await content.ReadAsync(delivery.WorkspaceId, delivery.ResponseId, cancellationToken);
            return await healthRecord.SendAsync(delivery.ResponseId, resource, target, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.DeliveryFailed(exception, delivery.WorkspaceId, delivery.ResponseId);
            return new DeliveryResult(DeliveryOutcome.Retry, "unexpected_error");
        }
    }

    private async Task FinishAsync(
        Delivery delivery, DeliveryResult result, bool isSimulated, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var isLast = delivery.Attempts > Waits.Count;
        var (status, next) = result.Outcome switch
        {
            DeliveryOutcome.Delivered => (DeliveryStatus.Delivered, now),
            DeliveryOutcome.Postponed => (DeliveryStatus.Pending, now + Vary(Limit(result.RetryAfter))),
            DeliveryOutcome.Retry when !isLast => (DeliveryStatus.Pending, now + WaitAfter(delivery.Attempts, result)),
            _ => (DeliveryStatus.NeedsAttention, now),
        };
        var isAttempt = result.Outcome != DeliveryOutcome.Postponed;
        var attempts = delivery.Attempts - (isAttempt ? 0 : 1);
        var error = result.Outcome == DeliveryOutcome.Delivered ? null
            : isAttempt ? result.Code
            : delivery.LastErrorCode;
        DateTimeOffset? deliveredAt = result.Outcome == DeliveryOutcome.Delivered ? now : null;
        var changed = await database.Deliveries
            .Where(row => row.Id == delivery.Id && row.LeaseId == delivery.LeaseId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(row => row.Status, status)
                    .SetProperty(row => row.Attempts, attempts)
                    .SetProperty(row => row.NextAttemptAt, next)
                    .SetProperty(row => row.LeaseId, (Guid?)null)
                    .SetProperty(row => row.LastErrorCode, error)
                    .SetProperty(row => row.ExternalId, result.ExternalId)
                    .SetProperty(row => row.DeliveredAt, deliveredAt),
                cancellationToken);
        if (changed == 0 || !isAttempt)
        {
            // Another worker has it now, or nothing was sent.
            return;
        }
        IntegrationTelemetry.Attempted(result.Code, isSimulated);
        switch (status)
        {
            case DeliveryStatus.Delivered:
                logger.Delivered(delivery.WorkspaceId, delivery.ResponseId, delivery.Attempts);
                break;
            case DeliveryStatus.Pending:
                logger.AttemptFailed(delivery.WorkspaceId, delivery.ResponseId, delivery.Attempts, result.Code);
                break;
            default:
                logger.NeedsAttention(delivery.WorkspaceId, delivery.ResponseId, delivery.Attempts, result.Code);
                break;
        }
    }

    private static TimeSpan WaitAfter(int attempt, DeliveryResult result)
    {
        var wait = Waits[Math.Min(attempt, Waits.Count) - 1];
        var asked = Limit(result.RetryAfter);
        return Vary(asked > wait ? asked : wait);
    }

    /// <summary>Another system can ask for a time in the past, or for a year.</summary>
    private static TimeSpan Limit(TimeSpan? asked) =>
        TimeSpan.FromTicks(Math.Clamp(asked?.Ticks ?? 0, 0, MaxPostponement.Ticks));

    /// <summary>Up to 20% more, so that not all deliveries come back at the same moment. Never less than asked.</summary>
#pragma warning disable CA5394 // Not a secret.
    private static TimeSpan Vary(TimeSpan wait) => wait * (1 + (0.2 * Random.Shared.NextDouble()));
#pragma warning restore CA5394

    /// <summary>For the metrics. A workspace that plays a failure does not count.</summary>
    public async Task MeasureAsync(CancellationToken cancellationToken)
    {
        var disturbed = database.SimulatorModes
            .Where(mode => mode.Service == ServiceNames.HealthRecord && mode.Mode != SimulatorModes.Normal)
            .Select(mode => mode.WorkspaceId);
        var open = database.Deliveries.Where(delivery =>
            delivery.Status != DeliveryStatus.Delivered && !disturbed.Contains(delivery.WorkspaceId));
        var needsAttention = await open.CountAsync(
            delivery => delivery.Status == DeliveryStatus.NeedsAttention, cancellationToken);
        var pending = open.Where(delivery => delivery.Status != DeliveryStatus.NeedsAttention);
        var count = await pending.CountAsync(cancellationToken);
        var oldest = await pending.MinAsync(delivery => (DateTimeOffset?)delivery.CreatedAt, cancellationToken);
        var now = time.GetUtcNow();
        IntegrationTelemetry.SetBacklog(count, needsAttention, now - (oldest ?? now));
    }
}

/// <summary>Sends due deliveries until the process stops. Requests do not wait for it.</summary>
internal sealed class DeliveryWorker(
    IServiceScopeFactory scopes,
    IOptions<IntegrationsOptions> options,
    TimeProvider time,
    ILogger<IntegrationEvents> logger) : BackgroundService
{
    /// <summary>Also the number of calls at the same time.</summary>
    private const int BatchSize = 8;
    private static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MeasureInterval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.SendsDeliveries || options.Value.HealthRecordUrl is null)
        {
            return;
        }
        var measuredAt = time.GetTimestamp() - (long)(MeasureInterval.TotalSeconds * time.TimestampFrequency);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (time.GetElapsedTime(measuredAt) >= MeasureInterval)
                {
                    // First, so that a measurement that fails does not stop the deliveries.
                    measuredAt = time.GetTimestamp();
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<DeliverySender>().MeasureAsync(stoppingToken);
                }
                if (await SendDueAsync(stoppingToken) < BatchSize)
                {
                    await Task.Delay(IdleTime, time, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // The lease of an open attempt ends, and then another worker takes it.
                return;
            }
            catch (Exception exception)
            {
                logger.WorkerFailed(exception);
                await Task.Delay(IdleTime, time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Returns the number of deliveries that were due.</summary>
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        List<Delivery> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<DeliverySender>()
                .ClaimAsync(BatchSize, cancellationToken);
        }
        await Task.WhenAll(due.Select(async delivery =>
        {
            // Each one with its own database context, because one context cannot run two queries at the same time.
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DeliverySender>().SendAsync(delivery, cancellationToken);
        }));
        return due.Count;
    }
}
