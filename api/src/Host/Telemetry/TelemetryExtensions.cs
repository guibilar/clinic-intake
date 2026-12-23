using Microsoft.Extensions.Logging.Console;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ClinicIntake.Host.Telemetry;

internal static class TelemetryExtensions
{
    /// <summary>
    /// JSON logs go to standard output always. Logs, traces, and metrics are also exported when
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.
    /// </summary>
    public static void AddTelemetry(this IHostApplicationBuilder builder, string serviceName)
    {
        var service = ServiceIdentity.For(serviceName, builder.Environment);
        builder.Services.AddSingleton(service);

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(console => console.FormatterName = JsonLogFormatter.FormatterName);
        builder.Services.AddSingleton<ConsoleFormatter>(_ => new JsonLogFormatter(service, TimeProvider.System));

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(service.Name, serviceVersion: service.Version)
                .AddAttributes([new("deployment.environment.name", service.Environment)]))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddSource("ClinicIntake.*")
                .AddNpgsql())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddMeter("ClinicIntake.*")
                .AddRuntimeInstrumentation()
                .AddNpgsqlInstrumentation())
            .WithLogging(logging => logging.AddProcessor<SafeLogProcessor>());

        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }
    }
}
