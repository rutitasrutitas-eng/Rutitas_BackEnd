using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace Rutitas.Api.Services;

// Academic local host only (ASPNETCORE_ENVIRONMENT=Testing): obtains short-lived access tokens
// from the developer's own CLI session (`az login`, `gcloud auth application-default login
// --impersonate-service-account`), so no key, secret or private credential is stored in the
// Backend. Tokens are cached in memory until shortly before expiry and are never logged.
// Adds no package dependency. Not used by Container Apps, which keeps its managed identity.
internal sealed class LocalCliTokenSource
{
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);

    private readonly string _tool;
    private readonly string[] _arguments;
    private readonly Func<string, (string Token, DateTimeOffset ExpiresAt)> _parse;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    private LocalCliTokenSource(string tool, string[] arguments,
        Func<string, (string, DateTimeOffset)> parse, TimeProvider clock)
    {
        _tool = tool;
        _arguments = arguments;
        _parse = parse;
        _clock = clock;
    }

    // Azure CLI token for a resource (e.g. https://cognitiveservices.azure.com) in one tenant.
    internal static LocalCliTokenSource AzureCli(string resource, string tenantId, TimeProvider clock)
    {
        if (!Guid.TryParseExact(tenantId, "D", out var tenant) || tenant == Guid.Empty)
            throw new InvalidOperationException("Local Azure CLI authentication requires a tenant GUID.");
        if (!Uri.TryCreate(resource, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            throw new InvalidOperationException("Local Azure CLI authentication requires an https resource.");

        return new LocalCliTokenSource("az",
            ["account", "get-access-token", "--resource", resource, "--tenant", tenant.ToString("D"),
             "--query", "{token:accessToken,expiresOn:expires_on}", "--output", "json"],
            output =>
            {
                using var json = JsonDocument.Parse(output);
                var token = json.RootElement.GetProperty("token").GetString() ?? string.Empty;
                var expires = json.RootElement.GetProperty("expiresOn");
                var epoch = expires.ValueKind == JsonValueKind.Number
                    ? expires.GetInt64()
                    : long.Parse(expires.GetString()!, NumberStyles.None, CultureInfo.InvariantCulture);
                return (token, DateTimeOffset.FromUnixTimeSeconds(epoch));
            }, clock);
    }

    // gcloud ADC token (with service-account impersonation configured by Security).
    // gcloud does not report expiry here; Google access tokens last ~60 minutes, so the
    // cache keeps them for 45 minutes at most.
    internal static LocalCliTokenSource GcloudAdc(TimeProvider clock) =>
        new("gcloud", ["auth", "application-default", "print-access-token"],
            output => (output.Trim(), clock.GetUtcNow().AddMinutes(50)), clock);

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_token is { } cached && _clock.GetUtcNow() < _expiresAt - RefreshMargin)
            return cached;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_token is { } again && _clock.GetUtcNow() < _expiresAt - RefreshMargin)
                return again;

            var (token, expiresAt) = _parse(await RunAsync(cancellationToken));
            if (string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace))
                throw new InvalidOperationException("Local CLI returned no usable token.");

            _token = token;
            _expiresAt = expiresAt;
            return token;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RunAsync(CancellationToken cancellationToken)
    {
        // On Windows `az` and `gcloud` are .cmd shims, which need cmd.exe to start.
        var start = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : _tool,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (OperatingSystem.IsWindows())
        {
            start.ArgumentList.Add("/d");
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add(_tool);
        }
        foreach (var argument in _arguments) start.ArgumentList.Add(argument);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CommandTimeout);
        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Local CLI could not start.");
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        _ = process.StandardError.ReadToEndAsync(timeout.Token); // drained, never logged
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Local CLI token request failed.");
        return await output;
    }
}
