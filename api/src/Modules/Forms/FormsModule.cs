using ClinicIntake.FormEngine;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Forms.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Modules.Forms;

/// <summary>Forms and their published versions.</summary>
public static class FormsModule
{
    private const int MaxSmallBytes = 4096;
    private const string OneYear = "private, max-age=31536000, immutable";

    public static IServiceCollection AddFormsModule(this IServiceCollection services, string connectionString) =>
        services
            .AddDbContext<FormsDbContext>(options => FormsDbContext.Configure(options, connectionString))
            .AddSingleton<FormVersionCache>()
            .AddScoped<IFormCatalog, FormCatalog>()
            .AddSingleton<FormsEvents>()
            .AddScoped<PublishingEndpoints>()
            .AddScoped<IWorkspaceSeed, WorkspaceForms>();

    public static IEndpointRouteBuilder MapFormsModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/forms", ListFormsAsync).WithName("listForms").AllowAnonymous();
        endpoints.MapGet("/api/form-versions/{id:guid}", GetVersionAsync)
            .WithName("getFormVersion")
            .AllowAnonymous()
            .Produces<object>(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status404NotFound);
        MapAdmin(endpoints.MapGroup("/api/admin").RequireAuthorization(StaffRoles.Admin));
        return endpoints;
    }

    private static void MapAdmin(RouteGroupBuilder admin)
    {
        admin.MapGet("/forms", AdminEndpoints.ListFormsAsync).WithName("listAdminForms");
        admin.MapPost("/forms", AdminEndpoints.CreateFormAsync).WithName("createForm").ProducesCreateProblems();
        admin.MapPost("/forms/{id:guid}/draft/validate", AdminEndpoints.CheckFormAsync).WithName("checkFormDraft");
        admin.MapGet("/forms/{id:guid}/versions", PublishingEndpoints.ListFormVersionsAsync).WithName("listFormVersions");
        admin.MapGet("/forms/{id:guid}/versions/{number:int}", PublishingEndpoints.GetFormVersionAsync)
            .WithName("getFormVersionContent");
        admin.MapPost("/forms/{id:guid}/versions", PublishingEndpoints.PublishFormAsync)
            .WithName("publishForm").ProducesPublishProblems();
        admin.MapPut("/forms/{id:guid}/active-version", PublishingEndpoints.ActivateAsync)
            .WithName("activateFormVersion")
            .WithMetadata(new RequestSizeLimitAttribute(MaxSmallBytes))
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        MapDraft<FormDraft>(admin, "/forms", "Form");

        admin.MapGet("/sections", AdminEndpoints.ListSectionsAsync).WithName("listSections");
        admin.MapPost("/sections", AdminEndpoints.CreateSectionAsync).WithName("createSection").ProducesCreateProblems();
        admin.MapPost("/sections/{id:guid}/draft/validate", AdminEndpoints.CheckSectionAsync).WithName("checkSectionDraft");
        admin.MapGet("/sections/{id:guid}/versions", PublishingEndpoints.ListSectionVersionsAsync)
            .WithName("listSectionVersions");
        admin.MapGet("/sections/{id:guid}/versions/{number:int}", PublishingEndpoints.GetSectionVersionAsync)
            .WithName("getSectionVersionContent");
        admin.MapPost("/sections/{id:guid}/versions", PublishingEndpoints.PublishSectionAsync)
            .WithName("publishSection").ProducesPublishProblems();
        admin.MapGet("/sections/{id:guid}/dependents", PublishingEndpoints.ListDependentsAsync).WithName("listDependents");
        admin.MapPost("/sections/{id:guid}/publish-dependents", PublishingEndpoints.PublishDependentsAsync)
            .WithName("publishDependents")
            .WithMetadata(new RequestSizeLimitAttribute(MaxSmallBytes))
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        MapDraft<SectionDraft>(admin, "/sections", "Section");
    }

    private static void MapDraft<TDraft>(RouteGroupBuilder admin, string path, string name)
        where TDraft : Draft
    {
        admin.MapGet(path + "/{id:guid}/draft", AdminEndpoints.GetDraftAsync<TDraft>).WithName($"get{name}Draft");
        admin.MapPut(path + "/{id:guid}/draft", AdminEndpoints.SaveDraftAsync<TDraft>)
            .WithName($"save{name}Draft")
            .WithMetadata(new RequestSizeLimitAttribute(FormDefinitionReader.MaxBytes))
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    private static void ProducesCreateProblems(this RouteHandlerBuilder endpoint) => endpoint
        .WithMetadata(new RequestSizeLimitAttribute(MaxSmallBytes))
        .ProducesProblem(StatusCodes.Status409Conflict)
        .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static void ProducesPublishProblems(this RouteHandlerBuilder endpoint) => endpoint
        .ProducesProblem(StatusCodes.Status409Conflict)
        .ProducesProblem(StatusCodes.Status412PreconditionFailed)
        .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status428PreconditionRequired);

    /// <summary>Applies the module's migrations.</summary>
    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.MigrateAloneAsync(cancellationToken);
    }

    /// <summary>Publishes the seeded sections and forms in one workspace.</summary>
    public static async Task SeedAsync(string connectionString, Guid workspaceId, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await new FormSeeder(database, workspaceId).SeedAsync(cancellationToken);
    }

    /// <summary>Deletes everything of one workspace. The versions, drafts, and links go with their form or section.</summary>
    public static async Task DeleteWorkspaceAsync(string connectionString, Guid id, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        // The forms first, because their versions refer to the versions of sections.
        await database.Forms.Where(form => form.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await database.Sections.Where(section => section.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
    }

    private static FormsDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<FormsDbContext>();
        FormsDbContext.Configure(options, connectionString);
        return new FormsDbContext(options.Options);
    }

    private static async Task<Ok<List<FormSummary>>> ListFormsAsync(
        IFormCatalog catalog, CancellationToken cancellationToken) =>
        TypedResults.Ok((await catalog.ListActiveAsync(cancellationToken))
            .Select(form => new FormSummary(form.FormId, form.Definition.Title)).ToList());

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
