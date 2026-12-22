using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Integrations.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ClinicIntake.Modules.Integrations;

/// <summary>What an admin sees and does. No answer of a patient is here.</summary>
internal static class IntegrationEndpoints
{
    /// <param name="status">Only deliveries with this status.</param>
    /// <param name="cursor">Where the earlier page ended.</param>
    /// <param name="limit">At most 100.</param>
    /// <param name="database">The deliveries.</param>
    /// <param name="workspace">The clinic.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    public static async Task<Results<Ok<Page<DeliveryView>>, ProblemHttpResult>> ListAsync(
        string? status,
        PageCursor? cursor,
        int? limit,
        IntegrationsDbContext database,
        ICurrentWorkspace workspace,
        CancellationToken cancellationToken)
    {
        if (status is not null && !DeliveryStatus.All.Contains(status))
        {
            return Problems.Of(StatusCodes.Status400BadRequest, "malformed_request");
        }
        var size = PageCursor.SizeOf(limit);
        var deliveries = database.Deliveries.Where(delivery => delivery.WorkspaceId == workspace.Id);
        if (status is not null)
        {
            deliveries = deliveries.Where(delivery => delivery.Status == status);
        }
        if (cursor is { } last)
        {
            deliveries = deliveries.Where(delivery => EF.Functions.LessThan(
                ValueTuple.Create(delivery.CreatedAt, delivery.Id), ValueTuple.Create(last.Time, last.Id)));
        }
        var rows = await deliveries
            .OrderByDescending(delivery => delivery.CreatedAt).ThenByDescending(delivery => delivery.Id)
            .Take(size + 1)
            .Select(delivery => new DeliveryView(
                delivery.Id,
                delivery.ResponseId,
                delivery.Slug,
                delivery.Version,
                delivery.Status,
                delivery.Attempts,
                delivery.CreatedAt,
                delivery.Status == DeliveryStatus.Pending ? delivery.NextAttemptAt : null,
                delivery.DeliveredAt,
                delivery.LastErrorCode,
                delivery.ExternalId))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(PageCursor.PageOf(rows, size, row => new PageCursor(row.CreatedAt, row.Id)));
    }

    /// <summary>Starts all attempts again for a delivery that needs attention.</summary>
    public static async Task<Results<NoContent, ProblemHttpResult>> RetryAsync(
        Guid id,
        IntegrationsDbContext database,
        ICurrentWorkspace workspace,
        ICurrentStaff staff,
        IAuditLog audit,
        TimeProvider time,
        ILogger<IntegrationEvents> logger,
        CancellationToken cancellationToken)
    {
        var own = database.Deliveries.AsNoTracking()
            .Where(candidate => candidate.Id == id && candidate.WorkspaceId == workspace.Id);
        if (await own.SingleOrDefaultAsync(cancellationToken) is not { } delivery)
        {
            return Problems.NotFound();
        }
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();
        // Two admins can do this at the same time. Only one of them changes the row.
        var changed = await own.Where(candidate => candidate.Status == DeliveryStatus.NeedsAttention)
            .ExecuteUpdateAsync(
                set => set.SetProperty(candidate => candidate.Status, DeliveryStatus.Pending)
                    .SetProperty(candidate => candidate.Attempts, 0)
                    .SetProperty(candidate => candidate.NextAttemptAt, now),
                cancellationToken);
        if (changed == 0)
        {
            return Problems.Of(StatusCodes.Status409Conflict, "delivery_not_failed");
        }
        var entry = new AuditEvent(
            AuditActions.DeliveryRetried, delivery.ResponseId, delivery.Slug, delivery.Version);
        await audit.AddAsync(database, staff, entry, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.Retried(workspace.Id, delivery.ResponseId, staff.Id);
        return TypedResults.NoContent();
    }

    public static async Task<Ok<IntegrationsState>> GetStateAsync(
        IntegrationsDbContext database,
        ICurrentWorkspace workspace,
        IOptions<IntegrationsOptions> options,
        CancellationToken cancellationToken)
    {
        var counts = await database.Deliveries
            .Where(delivery => delivery.WorkspaceId == workspace.Id && delivery.Status != DeliveryStatus.Delivered)
            .GroupBy(delivery => delivery.Status == DeliveryStatus.NeedsAttention)
            .Select(group => new { NeedsAttention = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var modes = await database.SimulatorModes.AsNoTracking().Where(mode => mode.WorkspaceId == workspace.Id)
            .ToDictionaryAsync(mode => mode.Service, mode => mode.Mode, cancellationToken);
        var hasSimulator = options.Value.SimulatorUrl is not null;
        return TypedResults.Ok(new IntegrationsState(
            [.. ServiceNames.All.Select(name => new IntegrationState(
                name, hasSimulator ? modes.GetValueOrDefault(name, SimulatorModes.Normal) : null))],
            counts.Where(row => !row.NeedsAttention).Sum(row => row.Count),
            counts.Where(row => row.NeedsAttention).Sum(row => row.Count)));
    }

    /// <summary>For the demo. It changes only the own workspace, and it does not exist without a simulator.</summary>
    public static async Task<Results<NoContent, ProblemHttpResult>> SetModeAsync(
        string name,
        SimulatorModeRequest request,
        IntegrationsDbContext database,
        ICurrentWorkspace workspace,
        IOptions<IntegrationsOptions> options,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (options.Value.SimulatorUrl is null || !ServiceNames.All.Contains(name))
        {
            return Problems.NotFound();
        }
        if (!SimulatorModes.All.Contains(request.Mode))
        {
            return Problems.Of(StatusCodes.Status400BadRequest, "malformed_request");
        }
        await database.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO integrations.simulator_mode (workspace_id, service, mode)
            VALUES ({workspace.Id}, {name}, {request.Mode})
            ON CONFLICT (workspace_id, service) DO UPDATE SET mode = excluded.mode
            """,
            cancellationToken);
        if (name == ServiceNames.HealthRecord)
        {
            // Else the next attempt can be hours away, and the admin does not see what the change does.
            var now = time.GetUtcNow();
            await database.Deliveries
                .Where(delivery => delivery.WorkspaceId == workspace.Id && delivery.Status == DeliveryStatus.Pending
                    && delivery.NextAttemptAt > now)
                .ExecuteUpdateAsync(set => set.SetProperty(delivery => delivery.NextAttemptAt, now), cancellationToken);
        }
        return TypedResults.NoContent();
    }
}

/// <param name="ResponseId">The submitted response.</param>
/// <param name="Slug">The name in addresses of the form.</param>
/// <param name="Version">Of the form.</param>
/// <param name="Status">"pending", "sending", "delivered", or "needs-attention".</param>
/// <param name="Attempts">Since the submission, or since the last retry by an admin.</param>
/// <param name="NextAttemptAt">Only for a pending delivery.</param>
/// <param name="LastErrorCode">Such as "timeout" or "http_503".</param>
/// <param name="ExternalId">In the health record system.</param>
public sealed record DeliveryView(
    Guid Id,
    Guid ResponseId,
    string Slug,
    int Version,
    string Status,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    string? LastErrorCode,
    string? ExternalId);

/// <param name="WaitingDeliveries">Deliveries that the system still tries to send.</param>
/// <param name="FailedDeliveries">Deliveries that need attention.</param>
public sealed record IntegrationsState(
    IReadOnlyList<IntegrationState> Services, int WaitingDeliveries, int FailedDeliveries);

/// <param name="Name">"medication-search" or "health-record".</param>
/// <param name="SimulatorMode">"normal", "slow", "failing", or "rejecting". Missing without a simulator.</param>
public sealed record IntegrationState(string Name, string? SimulatorMode);

public sealed record SimulatorModeRequest(string Mode);
