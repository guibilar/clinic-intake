using Microsoft.Extensions.Primitives;

namespace ClinicIntake.Host;

internal static class ApiConventions
{
    /// <summary>
    /// The API answers only with JSON, whatever a client accepts. Without this, a client that asks for HTML gets an
    /// error without a body. No response is stored by a browser or proxy, unless its endpoint says otherwise.
    /// </summary>
    public static void UseApiConventions(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        context.Request.Headers.Accept = StringValues.Empty;
        context.Response.OnStarting(() =>
        {
            if (StringValues.IsNullOrEmpty(context.Response.Headers.CacheControl))
            {
                context.Response.Headers.CacheControl = "no-store";
            }
            return Task.CompletedTask;
        });
        if (IsChangeFromAnotherSite(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new()
            {
                HttpContext = context,
                ProblemDetails = { Status = StatusCodes.Status403Forbidden, Extensions = { ["code"] = "cross_site_request" } },
            }).AsTask();
        }
        return next(context);
    });

    /// <summary>
    /// Browsers send this header and a page cannot change it. A client without it is not a browser, so it has no
    /// cookie of a victim.
    /// </summary>
    private static bool IsChangeFromAnotherSite(HttpRequest request) =>
        !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
        && request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site";
}
