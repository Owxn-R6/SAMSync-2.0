namespace SamSync.Api.Auth;

/// <summary>
/// Issue #15: defence in depth against cross-site request forgery, on top of SameSite=Strict cookies.
/// Every POST, PUT, PATCH or DELETE from the browser must carry <c>X-Requested-With: SamSync</c>. A page on another
/// site can't add a custom header without a CORS preflight, which only the configured origins pass.
/// API clients (Bearer token or X-Client-Id / X-Client-Secret) don't use the cookie, so they are exempt.
/// KEEP IN STEP with CSRF_HEADER in frontend/src/api/client.ts.
/// </summary>
public sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Requested-With";
    public const string HeaderValue = "SamSync";

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) ||
            HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
        {
            return next(context);
        }

        if (!request.Path.StartsWithSegments("/api") || ApiClientAuthService.HasApiCredentials(request))
        {
            return next(context);
        }

        if (string.Equals(request.Headers[HeaderName].ToString(), HeaderValue, StringComparison.Ordinal))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new
        {
            error = $"Missing {HeaderName} header.",
            code = "csrf_header_missing",
        });
    }
}
