using System.Diagnostics.Metrics;
using ClinicIntake.Host.Telemetry;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake;
using ClinicIntake.Modules.Integrations;

namespace ClinicIntake.Host;

/// <summary>Deletes what nobody can use any more: workspaces of the demo, sessions, drafts, and search results.</summary>
public sealed partial class CleanupWorker(string connectionString, TimeProvider time, ILogger<CleanupWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>A request that started before the end can still write for a moment.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);

    private static readonly Meter Meter = new("ClinicIntake.Cleanup");
    private static readonly Counter<long> Deleted = Meter.CreateCounter<long>("cleanup.workspaces.deleted");
    private static long _lastSuccess;

    // Without a first success there is no value, and the alert treats that as a problem too.
    private static readonly ObservableGauge<long> LastSuccess = Meter.CreateObservableGauge(
        "cleanup.last_success",
        () => Interlocked.Read(ref _lastSuccess) is var seconds and > 0
            ? [new Measurement<long>(seconds)]
            : Array.Empty<Measurement<long>>(),
        unit: "s");

    /// <summary>
    /// Not a web application. Without that, it answers on the port of the API, and a proxy that still knows an old address
    /// sends it the requests of patients.
    /// </summary>
    public static IHost CreateHost(string[] args)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args);
        builder.AddTelemetry(ServiceIdentity.Cleanup);
        var connectionString = builder.Configuration.RequireConnectionString("Cleanup");
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHostedService(services => new CleanupWorker(
            connectionString,
            services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<ILogger<CleanupWorker>>()));
        return builder.Build();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _ = LastSuccess;
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            await RunAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One workspace that cannot be deleted does not keep the others.</summary>
    /// <returns>True when nothing failed.</returns>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        var before = time.GetUtcNow() - Grace;
        var succeeded = await TryAsync(async () =>
        {
            await AccessModule.DeleteExpiredAsync(connectionString, before, cancellationToken);
            await IntakeModule.DeleteExpiredAsync(connectionString, before, cancellationToken);
            await IntegrationsModule.DeleteExpiredAsync(connectionString, before, cancellationToken);
        });
        List<Guid> expired = [];
        succeeded &= await TryAsync(async () =>
            expired = await AccessModule.FindExpiredWorkspacesAsync(connectionString, before, cancellationToken));
        foreach (var id in expired)
        {
            succeeded &= await TryAsync(async () =>
            {
                await IntegrationsModule.DeleteWorkspaceAsync(connectionString, id, cancellationToken);
                await IntakeModule.DeleteWorkspaceAsync(connectionString, id, cancellationToken);
                await AuditModule.DeleteWorkspaceAsync(connectionString, id, cancellationToken);
                await FormsModule.DeleteWorkspaceAsync(connectionString, id, cancellationToken);
                // Last, so that a run that stops before this finds the workspace again.
                await AccessModule.DeleteWorkspaceAsync(connectionString, id, cancellationToken);
                Deleted.Add(1);
                LogDeleted(id);
            });
        }
        if (succeeded)
        {
            Interlocked.Exchange(ref _lastSuccess, time.GetUtcNow().ToUnixTimeSeconds());
        }
        return succeeded;
    }

    private async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return false;
        }
    }

    [LoggerMessage(EventName = "cleanup.workspace_deleted", Level = LogLevel.Information,
        Message = "Deleted the expired workspace {WorkspaceId}")]
    private partial void LogDeleted(Guid workspaceId);

    [LoggerMessage(EventName = "cleanup.failed", Level = LogLevel.Error, Message = "A part of the cleanup failed")]
    private partial void LogFailed(Exception exception);
}
