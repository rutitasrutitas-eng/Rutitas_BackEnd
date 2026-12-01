using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed partial class MapsMockHttpTests
{
    private sealed record PrivacyEntry(string Category, int Id, LogLevel Level, string Text,
        Dictionary<string, object?> Fields);
    private sealed class PrivacyCapture : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider? scopes;
        public ConcurrentQueue<PrivacyEntry> Entries { get; } = new();
        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;
        public ILogger CreateLogger(string categoryName) => new Recorder(this, categoryName);
        public void Dispose() { }
        private sealed class Recorder(PrivacyCapture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => level != LogLevel.None;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
            {
                var fields = new Dictionary<string, object?>();
                if (state is IEnumerable<KeyValuePair<string, object?>> values)
                    foreach (var pair in values) fields[pair.Key] = pair.Value;
                var text = formatter(state, error) + " " + error?.ToString() + " " +
                    string.Join(" ", fields.Select(p => p.Key + "=" + p.Value));
                var scopeText = new List<string>();
                owner.scopes?.ForEachScope((scope, parts) =>
                {
                    parts.Add(scope?.ToString() ?? "");
                    if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                        parts.AddRange(pairs.Select(p => p.Key + "=" + p.Value));
                }, scopeText);
                owner.Entries.Enqueue(new(category, id.Id, level, text + " " + string.Join(" ", scopeText), fields));
            }
        }
    }

    // TestServer can return a response before Hosting.Diagnostics finishes
    // dispatching request-completion logs to every provider. Wait for the
    // captured completion records, never for an arbitrary fixed delay.
    private static async Task<PrivacyEntry[]> CompletedPrivacyEntriesAsync(
        PrivacyCapture capture, int requests)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var entries = capture.Entries.ToArray();
            if (entries.Count(e => e.Category == "Microsoft.AspNetCore.Hosting.Diagnostics" && e.Id == 2) >= requests &&
                entries.Count(e => e.Category == "Rutitas.HttpAudit" && e.Id == 1001) >= requests)
                return entries;
            await Task.Delay(20, budget.Token);
        }
    }

    [Fact]
    public async Task Privacy_HostingEventsRemainVisibleWithoutSensitiveValues()
    {
        using var factory = new TestApiFactory();
        using var capture = new PrivacyCapture();
        using var configured = Configure(factory);
        using var host = configured.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            logging.AddFilter("Microsoft.AspNetCore", LogLevel.Information);
            logging.AddProvider(capture);
        }));
        using var client = CreateClient(host);
        var token = await Authenticate(factory, client);
        const string marker = "SYNTHETIC-PRIVATE-MAPS-Q-849";
        using var search = await client.GetAsync(Prefix + "search?q=" + marker);
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var reverse = await client.GetAsync(Prefix + "reverse-geocode?latitude=20.1234567&longitude=-99.7654321");
        Assert.Equal(HttpStatusCode.NotFound, reverse.StatusCode);
        using var directions = await PostDirections(client, ValidDirections.Replace("20.02", "20.1234567").Replace("-99.02", "-99.7654321"));
        Assert.Equal(HttpStatusCode.OK, directions.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-invalid-token-849");
        using var denied = await client.GetAsync(Prefix + "search?q=" + marker);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        var entries = await CompletedPrivacyEntriesAsync(capture, 4);
        var hostLogs = entries.Where(e => e.Category == "Microsoft.AspNetCore.Hosting.Diagnostics").ToArray();
        Assert.Contains(hostLogs, e => e.Id == 1 && Equals(e.Fields.GetValueOrDefault("Module"), "maps"));
        Assert.Equal(4, hostLogs.Count(e => e.Id == 1));
        Assert.Equal(new[] { 200, 200, 401, 404 }, hostLogs.Where(e => e.Id == 2)
            .Select(e => Assert.IsType<int>(e.Fields.GetValueOrDefault("StatusCode"))).OrderBy(code => code).ToArray());
        Assert.Contains(hostLogs, e => e.Id == 2 && Equals(e.Fields.GetValueOrDefault("StatusCode"), 401));
        var audit = entries.Where(e => e.Category == "Rutitas.HttpAudit" && e.Id == 1001).ToArray();
        Assert.Equal(new[] { 200, 200, 401, 404 }, audit
            .Select(e => Assert.IsType<int>(e.Fields.GetValueOrDefault("StatusCode"))).OrderBy(code => code).ToArray());
        foreach (var code in new[] { 200, 404, 401 })
            Assert.Contains(audit, e => Equals(e.Fields.GetValueOrDefault("StatusCode"), code) &&
                e.Fields.GetValueOrDefault("TraceId") is string trace && trace.Length > 0);
        var logs = string.Join("\n", entries.Select(e => e.Text));
        foreach (var secret in new[] { marker, "20.1234567", "-99.7654321", token, "synthetic-invalid-token-849" })
            Assert.False(logs.Contains(secret, StringComparison.Ordinal), "Synthetic sensitive marker reached a log sink.");
    }

    [Fact]
    public async Task Privacy_AuthAndDeleteDiagnosticsRemainObservable()
    {
        using var factory = new TestApiFactory();
        using var capture = new PrivacyCapture();
        using var configured = Configure(factory, enabled: false);
        using var host = configured.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
        {
            logging.AddFilter("Microsoft.AspNetCore", LogLevel.Information);
            logging.AddProvider(capture);
        }));
        using var client = CreateClient(host);
        // No credentials and no authenticated deletion: no account is mutated.
        using var login = await client.PostAsync("/api/v1/auth/login", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.True((int)login.StatusCode is >= 400 and < 500);
        using var deletion = await client.DeleteAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, deletion.StatusCode);
        var entries = await CompletedPrivacyEntriesAsync(capture, 2);
        foreach (var module in new[] { "auth", "users" })
            Assert.Contains(entries, e => e.Category == "Microsoft.AspNetCore.Hosting.Diagnostics" && e.Id == 2 && Equals(e.Fields.GetValueOrDefault("Module"), module));
        Assert.Contains(entries, e => e.Category == "Rutitas.HttpAudit" && Equals(e.Fields.GetValueOrDefault("StatusCode"), 401) && e.Level == LogLevel.Warning);
        Assert.Contains(entries, e => e.Category.StartsWith("Microsoft.AspNetCore.Authentication", StringComparison.Ordinal));
        var logger = host.Services.GetService(typeof(ILoggerFactory)) as ILoggerFactory;
        Assert.NotNull(logger);
        logger.CreateLogger("JwtRevocation").LogError("Synthetic security diagnostic {ErrorType}", "SyntheticFailure");
        Assert.Contains(capture.Entries, e => e.Category == "JwtRevocation" && e.Level == LogLevel.Error && e.Text.Contains("SyntheticFailure", StringComparison.Ordinal));
    }
}
