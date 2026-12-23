using ClinicIntake.FormEngine;
using ClinicIntake.Host;
using ClinicIntake.Host.Errors;
using ClinicIntake.Host.Health;
using ClinicIntake.Host.Telemetry;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Audit;
using ClinicIntake.Modules.Forms;
using ClinicIntake.Modules.Intake;
using ClinicIntake.Modules.Integrations;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);
builder.AddTelemetry();

// `migrate` is a separate, short-lived run of the same image, so that only it holds the owner credentials.
if (args is ["migrate"])
{
    var owner = builder.Configuration.RequireConnectionString("Owner");
    await AccessModule.MigrateAsync(owner, CancellationToken.None);
    if (builder.Configuration["Demo:StaffPassword"] is { Length: > 0 } password)
    {
        await AccessModule.SeedStaffAsync(owner, AccessModule.SeededWorkspaceId, password, CancellationToken.None);
    }
    await AuditModule.MigrateAsync(owner, CancellationToken.None);
    await FormsModule.MigrateAsync(owner, CancellationToken.None);
    await FormsModule.SeedAsync(owner, AccessModule.SeededWorkspaceId, CancellationToken.None);
    await IntakeModule.MigrateAsync(owner, CancellationToken.None);
    await IntegrationsModule.MigrateAsync(owner, CancellationToken.None);
    return;
}

// `cleanup` is a second, small service of the same image. Its role can delete rows, which the API cannot.
if (args is ["cleanup"])
{
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddHostedService(services => new CleanupWorker(
        builder.Configuration.RequireConnectionString("Cleanup"),
        services.GetRequiredService<TimeProvider>(),
        services.GetRequiredService<ILogger<CleanupWorker>>()));
    await builder.Build().RunAsync();
    return;
}

var connectionString = builder.Configuration.RequireConnectionString("Database");

builder.Services.ConfigureHttpJsonOptions(options => FormJson.Configure(options.SerializerOptions));
builder.Services.AddApiDescription();
builder.Services.AddApiErrors();
builder.Services.AddClientReports();
builder.Services.AddDatabaseHealth(connectionString);
builder.Services.AddAccessModule(
    connectionString,
    builder.Configuration.GetSection("Demo").Get<DemoOptions>() ?? new DemoOptions(),
    secureCookies: builder.Configuration.GetValue("SecureCookies", defaultValue: true));
builder.Services.AddAuditModule(connectionString);
// The forms before the responses, because a new workspace gets its content in this order.
builder.Services.AddFormsModule(connectionString);
builder.Services.AddIntakeModule(connectionString);
builder.Services.AddIntegrationsModule(connectionString, builder.Configuration.GetSection("Integrations"));

var app = builder.Build();

app.UseClientAddresses();
app.UseApiConventions();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseVisitorWorkspaces();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealth();
app.MapClientReports();
app.MapAccessModule();
app.MapAuditModule();
app.MapFormsModule();
app.MapIntakeModule();
app.MapIntegrationsModule();
if (app.Configuration.GetValue<bool>("Diagnostics:Enabled"))
{
    app.MapDiagnostics();
}

await app.RunAsync();

/// <summary>Visible to the integration tests.</summary>
public partial class Program;
