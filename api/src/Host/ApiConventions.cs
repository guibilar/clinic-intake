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
        return next(context);
    });
}
