using System.Diagnostics;
using ClinicIntake.Modules.Access;
using ClinicIntake.Modules.Intake.Persistence;
using ClinicIntake.Modules.Integrations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicIntake.Modules.Intake;

/// <summary>Patient sessions, responses, flags, and reviews.</summary>
public static class IntakeModule
{
    private const int MaxAnswerBytes = 128 * 1024;

    public static IServiceCollection AddIntakeModule(this IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(TimeProvider.System);
        return services
            .AddDbContext<IntakeDbContext>(options => IntakeDbContext.Configure(options, connectionString))
            .AddHttpContextAccessor()
            .AddScoped<PatientSessions>()
            .AddScoped<IDeliveryContent, DeliveryContent>()
            .AddScoped<IWorkspaceSeed, SampleResponses>();
    }

    public static IEndpointRouteBuilder MapIntakeModule(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/responses", IntakeEndpoints.StartAsync)
            .WithName("startResponse")
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(1024))
            .ProducesProblem(StatusCodes.Status404NotFound);
        endpoints.MapGet("/api/responses/current", IntakeEndpoints.GetCurrentAsync)
            .WithName("getCurrentResponse")
            .AllowAnonymous();
        endpoints.MapPut("/api/responses/current/answers", IntakeEndpoints.SaveAsync)
            .AddEndpointFilter(MeasureSaveAsync)
            .WithName("saveAnswers")
            .AllowAnonymous()
            .WithMetadata(new RequestSizeLimitAttribute(MaxAnswerBytes))
            .ProducesChangeProblems()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);
        endpoints.MapPost("/api/responses/current/submit", IntakeEndpoints.SubmitAsync)
            .WithName("submitResponse")
            .AllowAnonymous()
            .ProducesChangeProblems();
        MapClinic(endpoints.MapGroup("/api/clinic").RequireAuthorization(StaffRoles.Clinician));
        return endpoints;
    }

    private static void MapClinic(RouteGroupBuilder clinic)
    {
        clinic.MapGet("/responses", ClinicEndpoints.ListAsync).WithName("listResponses");
        clinic.MapGet("/responses/{id:guid}", ClinicEndpoints.ReadAsync).WithName("readResponse");
        clinic.MapPost("/responses/{id:guid}/review", ClinicEndpoints.ReviewAsync).WithName("reviewResponse");
        clinic.MapGet("/responses/{id:guid}/fhir", ClinicEndpoints.ExportAsync)
            .WithName("exportResponse")
            .Produces<object>(StatusCodes.Status200OK, contentType: ClinicEndpoints.FhirJson)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.MigrateAloneAsync(cancellationToken);
    }

    /// <summary>The flags and patient sessions go with their response.</summary>
    public static async Task DeleteWorkspaceAsync(string connectionString, Guid id, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        await database.Responses.Where(response => response.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Deletes the patient sessions that ended before this time, and the drafts that nobody can open any more: a draft
    /// starts together with its only session.
    /// </summary>
    public static async Task DeleteExpiredAsync(
        string connectionString, DateTimeOffset before, CancellationToken cancellationToken)
    {
        await using var database = Open(connectionString);
        var oldestStart = before - PatientSession.Lifetime;
        await database.Responses
            .Where(response => response.SubmittedAt == null && response.StartedAt < oldestStart)
            .ExecuteDeleteAsync(cancellationToken);
        await database.Sessions.Where(session => session.ExpiresAt < before).ExecuteDeleteAsync(cancellationToken);
    }

    private static IntakeDbContext Open(string connectionString)
    {
        var options = new DbContextOptionsBuilder<IntakeDbContext>();
        IntakeDbContext.Configure(options, connectionString);
        return new IntakeDbContext(options.Options);
    }

    private static async ValueTask<object?> MeasureSaveAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var start = Stopwatch.GetTimestamp();
        string? problem = "error";
        try
        {
            var result = await next(context);
            var details = ((result as INestedHttpResult)?.Result ?? result) as ProblemHttpResult;
            problem = details?.ProblemDetails.Extensions["code"] as string;
            return result;
        }
        finally
        {
            IntakeMetrics.Saved(Stopwatch.GetElapsedTime(start), problem);
        }
    }

    private static RouteHandlerBuilder ProducesChangeProblems(this RouteHandlerBuilder endpoint) => endpoint
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status412PreconditionFailed)
        .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status428PreconditionRequired);
}
