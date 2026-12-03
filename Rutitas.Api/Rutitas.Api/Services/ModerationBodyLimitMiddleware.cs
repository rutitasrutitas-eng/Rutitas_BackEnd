using Microsoft.AspNetCore.Mvc;

namespace Rutitas.Api.Services;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ModerationBodyLimitAttribute(
    int maxBytes) : Attribute
{
    public int MaxBytes { get; } = maxBytes;
}

public sealed class ModerationBodyLimitMiddleware(
    RequestDelegate next)
{
    private static readonly SemaphoreSlim RequestSlots =
        new(4, 4);

    public async Task InvokeAsync(HttpContext context)
    {
        var metadata = context.GetEndpoint()?
            .Metadata
            .GetMetadata<ModerationBodyLimitAttribute>();

        if (metadata is null)
        {
            await next(context);
            return;
        }

        var request = context.Request;
        var cancellationToken = context.RequestAborted;
        var limit = metadata.MaxBytes;

        context.Response.Headers.CacheControl = "no-store";

        if (request.ContentLength > limit)
        {
            await Reject(
                context,
                413,
                "Moderation request too large.");

            return;
        }

        if (!RequestSlots.Wait(0, cancellationToken))
        {
            await Reject(
                context,
                503,
                "Moderation temporarily unavailable.");

            return;
        }

        var original = request.Body;

        try
        {
            using var bounded = new MemoryStream();

            var buffer = new byte[8192];

            try
            {
                while (true)
                {
                    var remaining = limit - bounded.Length;

                    var count = (int)Math.Min(
                        buffer.Length,
                        remaining + 1);

                    var read = await original.ReadAsync(
                        buffer.AsMemory(0, count),
                        cancellationToken);

                    if (read == 0)
                    {
                        break;
                    }

                    if (bounded.Length + read > limit)
                    {
                        await Reject(
                            context,
                            413,
                            "Moderation request too large.");

                        return;
                    }

                    await bounded.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }
            }
            catch (BadHttpRequestException exception)
            {
                await Reject(
                    context,
                    exception.StatusCode == 413
                        ? 413
                        : 400,
                    "Invalid moderation request.");

                return;
            }

            bounded.Position = 0;
            request.Body = bounded;

            await next(context);
        }
        finally
        {
            request.Body = original;
            RequestSlots.Release();
        }
    }

    private static Task Reject(
        HttpContext context,
        int status,
        string title)
    {
        context.Response.StatusCode = status;

        return context.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Title = title,
                Status = status,
                Extensions =
                {
                    ["traceId"] = context.TraceIdentifier
                }
            },
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }
}
