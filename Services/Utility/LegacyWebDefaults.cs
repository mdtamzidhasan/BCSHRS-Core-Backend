namespace BCSHRS.Services.Utility;

/// <summary>What the legacy Web.config did for every response: the customErrors pages (500, 403, 404) and the header <c>X-Frame-Options: SAMEORIGIN</c>.</summary>
public static class LegacyWebDefaults
{
    public const string InternalError = "Internal error occured.";
    public const string Forbidden = "Sorry, but the page you are looking for is forbidden .";
    public const string NotFound = "Sorry, but the page you are looking for has not been found.Try checking the url for error ,then hit the refresh button on your browser.";

    /// <summary>
    /// legacy customErrors (500, 403, 404): a page of the site said so; for the API the same texts come as { message }. The unhandled exception is logged by the handler. Other codes keep what the
    /// controller wrote (a 401 or a 400 with its own message).
    /// </summary>
    public static IApplicationBuilder UseLegacyErrorPages(this IApplicationBuilder app)
    {
        app.UseExceptionHandler(handler => handler.Run(async context =>
        {
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new { message = InternalError });
        }));
        app.UseStatusCodePages(async context =>
        {
            var response = context.HttpContext.Response;
            var message = response.StatusCode switch
            {
                StatusCodes.Status403Forbidden => Forbidden,
                StatusCodes.Status404NotFound => NotFound,
                _ => null,
            };
            if (message is null) return;
            response.ContentType = "application/json";
            await response.WriteAsJsonAsync(new { message });
        });
        return app;
    }

    /// <summary>legacy Web.config: <c>&lt;add name="X-Frame-Options" value="SAMEORIGIN" /&gt;</c> on every response.</summary>
    public static IApplicationBuilder UseLegacyHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() => { context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN"; return Task.CompletedTask; });
            await next();
        });
}
