using Microsoft.AspNetCore.Diagnostics;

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
        else
        {
            LogRequestFailed(exception);
            httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext });
    }

    [LoggerMessage(EventName = "request.failed", Level = LogLevel.Error, Message = "A request failed unexpectedly")]
    private partial void LogRequestFailed(Exception exception);
}
