namespace Admin.Api.Auth;

/// <summary>
/// Defence in depth against cross-site request forgery, on top of SameSite=Strict cookies: every POST, PUT, PATCH or DELETE
/// must carry <c>X-Requested-With: SamSync</c>, which a page on another site can't add without a CORS preflight.
/// KEEP IN STEP with SamSync.Api/Auth/CsrfHeaderMiddleware.cs and admin-frontend/src/api/adminApi.ts.
/// </summary>
public sealed class CsrfHeaderMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Requested-With";
    public const string HeaderValue = "SamSync";

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) ||
            HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method) ||
            !request.Path.StartsWithSegments("/api") ||
            string.Equals(request.Headers[HeaderName].ToString(), HeaderValue, StringComparison.Ordinal))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new { error = $"Missing {HeaderName} header.", code = "csrf_header_missing" });
    }
}
