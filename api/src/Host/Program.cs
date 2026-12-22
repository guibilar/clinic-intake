using ClinicIntake.Host;
using ClinicIntake.Host.Errors;
using ClinicIntake.Host.Health;
using ClinicIntake.Host.Telemetry;
using ClinicIntake.Modules.Access;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);
builder.AddTelemetry();

// `migrate` is a separate, short-lived run of the same image, so that only it holds the owner credentials.
if (args is ["migrate"])
{
    await AccessModule.MigrateAsync(builder.Configuration.RequireConnectionString("Owner"), CancellationToken.None);
    return;
}

var connectionString = builder.Configuration.RequireConnectionString("Database");

builder.Services.AddApiErrors();
builder.Services.AddDatabaseHealth(connectionString);
builder.Services.AddAccessModule(connectionString);

var app = builder.Build();

app.UseApiConventions();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapHealth();
app.MapAccessModule();
if (app.Configuration.GetValue<bool>("Diagnostics:Enabled"))
{
    app.MapDiagnostics();
}

await app.RunAsync();

/// <summary>Visible to the integration tests.</summary>
public partial class Program;
