using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace ClinicIntake.Host.Tests;

/// <summary>The real host, with its telemetry kept in memory.</summary>
internal sealed class ApiFactory(string connectionString, bool diagnostics = true) : WebApplicationFactory<Program>
{
    public List<LogRecord> Logs { get; } = [];
    public List<Activity> Spans { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Database", connectionString);
        builder.UseSetting("Diagnostics:Enabled", diagnostics.ToString());
        builder.ConfigureTestServices(services =>
        {
            services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(Logs));
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(Spans));
        });
    }
}
