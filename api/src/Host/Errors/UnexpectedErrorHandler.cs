using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace ClinicIntake.Host.Errors;

/// <summary>Logs an unhandled exception once, and answers without any internal detail.</summary>
internal sealed partial class UnexpectedErrorHandler(
    IProblemDetailsService problemDetails,
    ILogger<UnexpectedErrorHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is BadHttpRequestException badRequest)
        {
            httpContext.Response.StatusCode = badRequest.StatusCode;
        }
        else if (IsDatabaseUnavailable(exception))
        {
            LogRequestFailed(exception);
            httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        else
        {
            LogRequestFailed(exception);
            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext });
    }

    /// <summary>EF Core puts the original exception inside its own.</summary>
    private static bool IsDatabaseUnavailable(Exception? exception) =>
        exception is NpgsqlException { IsTransient: true }
        || (exception is not null && IsDatabaseUnavailable(exception.InnerException));

    [LoggerMessage(EventName = "request.failed", Level = LogLevel.Error, Message = "A request failed unexpectedly")]
    private partial void LogRequestFailed(Exception exception);
}
