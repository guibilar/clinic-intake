using System.Diagnostics;
using ClinicIntake.Modules.Access;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace ClinicIntake.Host.Tests;

/// <summary>The real host, with its telemetry kept in memory.</summary>
internal sealed class ApiFactory(
    string connectionString, bool diagnostics = true, Guid? workspaceId = null, TimeProvider? time = null,
    Action<IWebHostBuilder>? configure = null)
    : WebApplicationFactory<Program>
{
    public List<LogRecord> Logs { get; } = [];
    public List<Activity> Spans { get; } = [];
    public List<Metric> Metrics { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Database", connectionString);
        builder.UseSetting("Diagnostics:Enabled", diagnostics.ToString());
        // The test client speaks HTTP and would drop a secure cookie.
        builder.UseSetting("SecureCookies", "false");
        configure?.Invoke(builder);
        builder.ConfigureTestServices(services =>
        {
            services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(Logs));
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(Spans));
            services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddInMemoryExporter(Metrics));
            if (workspaceId is { } id)
            {
                services.AddSingleton<ICurrentWorkspace>(new FixedWorkspace(id));
            }
            if (time is not null)
            {
                services.AddSingleton(time);
            }
        });
    }
}

internal sealed class FixedWorkspace(Guid id) : ICurrentWorkspace
{
    public Guid Id => id;
}
