using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Modules.Forms;

/// <summary>Forms and their published versions.</summary>
public static class FormsModule
{
    private const string OneYear = "private, max-age=31536000, immutable";

    public static IServiceCollection AddFormsModule(this IServiceCollection services, string connectionString) =>
        services
            .AddDbContext<FormsDbContext>(options => FormsDbContext.Configure(options, connectionString))
            .AddSingleton<FormVersionCache>()
            .AddScoped<IFormCatalog, FormCatalog>();

    public static IEndpointRouteBuilder MapFormsModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/forms", ListFormsAsync).WithName("listForms");
        endpoints.MapGet("/api/form-versions/{id:guid}", GetVersionAsync)
            .WithName("getFormVersion")
            .Produces<object>(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status404NotFound);
        return endpoints;
    }

    /// <summary>Applies the module's migrations and publishes the seeded forms.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<FormsDbContext>();
        FormsDbContext.Configure(options, connectionString);
        await using var database = new FormsDbContext(options.Options);
        await database.Database.MigrateAsync(cancellationToken);
        await FormSeeder.SeedAsync(database, AccessModule.SeededWorkspaceId, cancellationToken);
    }

    private static async Task<Ok<List<FormSummary>>> ListFormsAsync(
        FormsDbContext database, IFormCatalog catalog, ICurrentWorkspace workspace, CancellationToken cancellationToken)
    {
        var ids = await database.Forms
            .Where(form => form.WorkspaceId == workspace.Id && form.ActiveVersionId != null)
            .OrderBy(form => form.Slug)
            .Select(form => form.Id)
            .ToListAsync(cancellationToken);
        var forms = new List<FormSummary>(ids.Count);
        foreach (var id in ids)
        {
            if (await catalog.FindActiveAsync(id, cancellationToken) is { } form)
            {
                forms.Add(new FormSummary(form.FormId, form.Definition.Title));
            }
        }
        return TypedResults.Ok(forms);
    }

    private static async Task<IResult> GetVersionAsync(
        Guid id, IFormCatalog catalog, HttpResponse response, CancellationToken cancellationToken)
    {
        if (await catalog.FindVersionAsync(id, cancellationToken) is not { } form)
        {
            return TypedResults.NotFound();
        }
        response.Headers.CacheControl = OneYear;
        return TypedResults.Bytes(form.PatientJson, "application/json");
    }
}

public sealed record FormSummary(Guid Id, string Title);
