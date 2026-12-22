using System.Security.Cryptography;

namespace SamSync.Api.Services;

/// <summary>A list the app reloads in the background: unchanged answers are sent as 304 with no body (issue #181).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RevalidateAttribute : Attribute;

public static class Revalidation
{
    /// <summary>
    /// Runs after authorization, and the action still runs and filters for this caller, so a 304 only ever means
    /// "what you would get now is what you already have". The database is read either way.
    /// </summary>
    public static IApplicationBuilder UseRevalidation(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RevalidateAttribute>() is null)
        {
            await next(context);
            return;
        }

        var response = context.Response;
        var body = response.Body;
        using var buffer = new MemoryStream();
        response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            response.Body = body;
        }

        if (response.StatusCode == StatusCodes.Status200OK)
        {
            // Weak, because the same content goes out compressed or not. no-store: customer data must not reach disk (#213),
            // so the app holds the tag and the data in memory itself.
            var tag = $"W/\"{Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))}\"";
            response.Headers.ETag = tag;
            response.Headers.CacheControl = "no-store";
            if (context.Request.Headers.IfNoneMatch == tag)
            {
                response.StatusCode = StatusCodes.Status304NotModified;
                response.ContentLength = null;
                response.ContentType = null;
                return;
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(body, context.RequestAborted);
    });
}
