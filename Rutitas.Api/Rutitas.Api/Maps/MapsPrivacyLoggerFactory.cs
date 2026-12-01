using System.Diagnostics;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Rutitas.Api.Maps;

// Keep the existing providers and levels. Rewrite only the framework request
// lifecycle events that can contain raw URL data, before any sink receives them.
public sealed class MapsPrivacyLoggerFactory : ILoggerFactory
{
    private const string Hosting = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private readonly LoggerFactory inner;

    public MapsPrivacyLoggerFactory(IEnumerable<ILoggerProvider> providers,
        IOptionsMonitor<LoggerFilterOptions> filters, IOptions<LoggerFactoryOptions> options)
    {
        inner = new LoggerFactory(providers, filters, options);
    }

    public static void Add(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<ILoggerFactory, MapsPrivacyLoggerFactory>());
        // No new HTTP logging middleware. If used, the defaults contain no URL,
        // headers, request/response body or content-type supplied by the client.
        services.Configure<HttpLoggingOptions>(o => o.LoggingFields =
            HttpLoggingFields.RequestMethod | HttpLoggingFields.ResponseStatusCode | HttpLoggingFields.Duration);
    }

    public ILogger CreateLogger(string categoryName)
    {
        var logger = inner.CreateLogger(categoryName);
        return categoryName == Hosting ? new HostingLogger(logger) : logger;
    }
    public void AddProvider(ILoggerProvider provider) => inner.AddProvider(provider);
    public void Dispose() => inner.Dispose();

    private static object? Field<T>(T state, string name) =>
        state is IEnumerable<KeyValuePair<string, object?>> fields
            ? fields.FirstOrDefault(p => p.Key == name).Value : null;

    private static string Method(object? value) => value is string method &&
        method is "GET" or "POST" or "PATCH" or "DELETE" or "PUT" or "HEAD" or "OPTIONS"
        ? method : "OTHER";

    // Keep known module identifiers, never an arbitrary request path or ID.
    private static string Module(object? value)
    {
        if (value is not string path) return "other";
        foreach (var name in new[] { "maps", "auth", "users", "routes", "moderation", "published-routes", "trips", "bookings", "idempotency" })
            if (path.Equals("/api/v1/" + name, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/api/v1/" + name + "/", StringComparison.OrdinalIgnoreCase)) return name;
        return "other";
    }

    private sealed class HostingLogger(ILogger logger) : ILogger
    {
        public bool IsEnabled(LogLevel level) => logger.IsEnabled(level);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            if (Field(state, "RequestPath") is not null)
            {
                // RequestId is assigned by the HTTP server, not copied from a header.
                var requestId = Field(state, "RequestId") as string;
                return logger.BeginScope(new Dictionary<string, object?>
                {
                    ["RequestId"] = requestId,
                    ["Module"] = Module(Field(state, "RequestPath"))
                });
            }
            return logger.BeginScope(state);
        }
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (id.Id is not (1 or 2 or 16))
            {
                // Startup, shutdown and other events retain their existing semantics.
                logger.Log(level, id, state, exception, formatter);
                return;
            }
            var method = Method(Field(state, "Method"));
            var module = Module(Field(state, "Path"));
            var status = Field(state, "StatusCode") is int code ? code : 0;
            var elapsed = Field(state, "ElapsedMilliseconds") is double ms && double.IsFinite(ms) ? ms : 0d;
            // Do not forward original state, original formatter or exception text.
            logger.Log(level, id,
                "HTTP lifecycle {LifecycleEvent} {Method} {Module} status={StatusCode} elapsedMs={ElapsedMilliseconds}",
                id.Id, method, module, status, elapsed);
        }
    }

    public static void Use(WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Rutitas.HttpAudit");
        app.Use(async (context, next) =>
        {
            var start = Stopwatch.GetTimestamp();
            var failed = false;
            try { await next(context); }
            catch (Exception ex)
            {
                failed = true;
                logger.LogError("HTTP pipeline failure {ErrorType} traceId={TraceId}", ex.GetType().Name, context.TraceIdentifier);
                throw;
            }
            finally
            {
                var status = failed && !context.Response.HasStarted ? 500 : context.Response.StatusCode;
                var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
                var level = status >= 500 ? LogLevel.Error : status >= 400 ? LogLevel.Warning : LogLevel.Information;
                logger.Log(level, new EventId(1001, "RequestAudit"),
                    "HTTP audit {Method} route={RouteTemplate} status={StatusCode} traceId={TraceId} elapsedMs={ElapsedMilliseconds}",
                    Method(context.Request.Method), route, status, context.TraceIdentifier, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        });
    }
}
