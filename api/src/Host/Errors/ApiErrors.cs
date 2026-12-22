using System.Diagnostics;

namespace ClinicIntake.Host.Errors;

internal static class ApiErrors
{
    public const string UnexpectedCode = "unexpected_error";

    /// <summary>Every error is Problem Details with a stable <c>code</c> and the <c>traceId</c> that finds it.</summary>
    public static IServiceCollection AddApiErrors(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var extensions = context.ProblemDetails.Extensions;
            extensions["traceId"] = Activity.Current?.TraceId.ToHexString();
            extensions.TryAdd("code", CodeFor(context.ProblemDetails.Status));
        });
        services.AddExceptionHandler<UnexpectedErrorHandler>();
        return services;
    }

    private static string CodeFor(int? status) => status switch
    {
        StatusCodes.Status400BadRequest => "malformed_request",
        StatusCodes.Status413PayloadTooLarge => "request_too_large",
        StatusCodes.Status401Unauthorized => "not_signed_in",
        StatusCodes.Status403Forbidden => "role_not_allowed",
        StatusCodes.Status404NotFound => "not_found",
        StatusCodes.Status405MethodNotAllowed => "method_not_allowed",
        StatusCodes.Status415UnsupportedMediaType => "unsupported_media_type",
        StatusCodes.Status503ServiceUnavailable => "database_unavailable",
        >= 500 => UnexpectedCode,
        _ => "request_failed",
    };
}
