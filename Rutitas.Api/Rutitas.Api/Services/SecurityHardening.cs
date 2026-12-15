using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Rutitas.Api.Services;

// OWASP Secure Headers for a JSON API, HSTS over HTTPS, no Server banner and
// liveness/readiness probes. Probes return only "Healthy"/"Unhealthy": no
// exception text, host names or dependency details are exposed.
public static class SecurityHardening
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";
    private const string ReadyTag = "ready";

    public static void AddServices(WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        builder.Services.AddHealthChecks()
            .AddCheck<MongoReadinessCheck>("mongodb", HealthStatus.Unhealthy, [ReadyTag], TimeSpan.FromSeconds(3));
    }

    // Behind a TLS-terminating ingress (Azure Container Apps) the app sees HTTP; only when
    // explicitly enabled, X-Forwarded-Proto restores the original scheme so HSTS is emitted.
    public const string ForwardedHeadersFlag = "ForwardedHeaders:Enabled";

    // Registered first so every response, including 401/404/429, carries the headers.
    public static void UseSecurityHeaders(WebApplication app)
    {
        if (app.Configuration.GetValue<bool>(ForwardedHeadersFlag))
        {
            var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto };
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            app.UseForwardedHeaders(options);
        }
        UseHeaders(app);
    }

    private static void UseHeaders(WebApplication app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["X-Frame-Options"] = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Content-Security-Policy"] =
                    "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                if (context.Request.IsHttps)
                {
                    headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
                }
                headers.Remove("Server");
                headers.Remove("X-Powered-By");
                return Task.CompletedTask;
            });
            await next(context);
        });

    public static void MapHealth(WebApplication app)
    {
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = _ => false })
            .DisableRateLimiting();
        app.MapHealthChecks(ReadyPath, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(ReadyTag)
        });
    }
}

internal sealed class MongoReadinessCheck(IMongoDatabase database) : IHealthCheck
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            await database.RunCommandAsync<BsonDocument>(
                new BsonDocument("ping", 1), cancellationToken: limit.Token).ConfigureAwait(false);
            return HealthCheckResult.Healthy();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Details stay out of the response; the probe only says "not ready".
            return HealthCheckResult.Unhealthy();
        }
    }
}
