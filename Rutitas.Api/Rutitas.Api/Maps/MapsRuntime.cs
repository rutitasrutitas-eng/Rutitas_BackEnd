using System.Threading.RateLimiting;
using Rutitas.Application.Maps;

namespace Rutitas.Api.Maps;

public sealed class MapsRuntime : IDisposable
{
    private readonly FixedWindowRateLimiter _global;

    private readonly PartitionedRateLimiter<string>
        _perUser;

    private readonly TimeSpan _timeout;

    public bool Enabled { get; }

    public string Provider { get; }

    public MapsRuntime(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        Enabled = configuration.GetValue(
            "Maps:Enabled", false);

        Provider = MapsProviders.Resolve(
            configuration["Maps:Provider"]);

        if (Provider == MapsProviders.Mock &&
            Enabled &&
            !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "Maps Mock requires Testing.");
        }

        if (Provider == MapsProviders.AzureMaps)
        {
            ReadAccountId(configuration);
        }

        var lookupLimit = ReadLimit(
            configuration,
            "Maps:LookupPerMinute", 10, 100);

        var directionsLimit = ReadLimit(
            configuration,
            "Maps:DirectionsPerMinute", 5, 50);

        var globalLimit = ReadLimit(
            configuration,
            "Maps:GlobalPerMinute", 100, 1000);

        var timeoutMs = ReadLimit(
            configuration,
            "Maps:TimeoutMilliseconds", 8000, 30000);

        _timeout =
            TimeSpan.FromMilliseconds(timeoutMs);

        _global = new FixedWindowRateLimiter(
            Window(globalLimit));

        _perUser =
            PartitionedRateLimiter.Create<string, string>(
                key =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        key,
                        value => Window(
                            value.StartsWith(
                                "directions:",
                                StringComparison.Ordinal)
                            ? directionsLimit
                            : lookupLimit)));
    }

    public static Guid ReadAccountId(
        IConfiguration configuration)
    {
        var value =
            configuration["Maps:Azure:AccountId"];

        if (!Guid.TryParse(value, out var accountId) ||
            accountId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Azure Maps account ID is required.");
        }

        return accountId;
    }

    private static int ReadLimit(
        IConfiguration configuration,
        string name,
        int fallback,
        int maximum)
    {
        var value =
            configuration.GetValue(name, fallback);

        if (value < 1 || value > maximum)
        {
            throw new InvalidOperationException(
                "Invalid Maps configuration.");
        }

        return value;
    }

    private static FixedWindowRateLimiterOptions
        Window(int limit) =>
            new()
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            };

    public bool TryAdmit(
        string subject,
        bool directions,
        out int retryAfter)
    {
        retryAfter = 60;

        var key = (directions
            ? "directions:"
            : "lookup:") + subject;

        using var user =
            _perUser.AttemptAcquire(key);

        if (!user.IsAcquired)
        {
            if (user.TryGetMetadata(
                    MetadataName.RetryAfter,
                    out var delay))
            {
                retryAfter = Math.Max(
                    1, (int)Math.Ceiling(
                        delay.TotalSeconds));
            }

            return false;
        }

        using var global =
            _global.AttemptAcquire();

        if (!global.IsAcquired)
        {
            if (global.TryGetMetadata(
                    MetadataName.RetryAfter,
                    out var delay))
            {
                retryAfter = Math.Max(
                    1, (int)Math.Ceiling(
                        delay.TotalSeconds));
            }

            return false;
        }

        return true;
    }

    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken requestToken)
    {
        requestToken.ThrowIfCancellationRequested();

        using var budget =
            CancellationTokenSource
                .CreateLinkedTokenSource(requestToken);

        budget.CancelAfter(_timeout);

        try
        {
            var result =
                await operation(budget.Token)
                    .WaitAsync(budget.Token);

            budget.Token.ThrowIfCancellationRequested();

            return result;
        }
        catch (OperationCanceledException)
            when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (budget.IsCancellationRequested)
        {
            throw new TimeoutException(
                "Maps provider timeout.");
        }
        catch (MapsUnavailableException)
        {
            throw;
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (MapsProviderException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new MapsProviderException();
        }
    }

    public void Dispose()
    {
        _perUser.Dispose();
        _global.Dispose();
    }
}
