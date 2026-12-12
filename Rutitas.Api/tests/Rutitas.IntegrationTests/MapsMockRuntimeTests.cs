using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Rutitas.Api.Maps;
using Xunit;

namespace Rutitas.IntegrationTests;

public sealed class MapsMockRuntimeTests
{
    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";

        public string ApplicationName { get; set; } = "Rutitas.Api";

        public string ContentRootPath { get; set; } = ".";

        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }

    private static IConfiguration Configuration(
        params (string Key, string Value)[] entries) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                entries.ToDictionary(
                    item => item.Key,
                    item => (string?)item.Value))
            .Build();

    [Fact]
    public void DefaultRuntime_IsDisabled()
    {
        using var runtime = new MapsRuntime(
            Configuration(),
            new TestEnvironment());

        Assert.False(runtime.Enabled);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("Staging")]
    public void EnabledOutsideTesting_IsRejected(
        string environment)
    {
        Assert.Throws<InvalidOperationException>(() =>
            new MapsRuntime(
                Configuration(("Maps:Enabled", "true")),
                new TestEnvironment
                {
                    EnvironmentName = environment
                }));
    }

    [Fact]
    public void RealProvider_WithoutAccount_IsRejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new MapsRuntime(
                Configuration(
                    ("Maps:Enabled", "true"),
                    ("Maps:Provider", "AzureMaps")),
                new TestEnvironment()));
    }

    [Fact]
    public void AzureMaps_WithAccount_IsAllowed()
    {
        using var runtime = new MapsRuntime(
            Configuration(
                ("Maps:Enabled", "true"),
                ("Maps:Provider", "AzureMaps"),
                ("Maps:Azure:AccountId",
                    "bbbbbbbb-0000-4000-8000-000000000001")),
            new TestEnvironment());

        Assert.True(runtime.Enabled);
        Assert.Equal("azure-maps", runtime.Provider);
    }

    [Fact]
    public void UnknownProvider_IsRejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new MapsRuntime(
                Configuration(
                    ("Maps:Enabled", "true"),
                    ("Maps:Provider", "OtherMaps")),
                new TestEnvironment()));
    }

    [Fact]
    public void TestingMock_IsAllowed()
    {
        using var runtime = new MapsRuntime(
            Configuration(
                ("Maps:Enabled", "true"),
                ("Maps:Provider", "Mock")),
            new TestEnvironment());

        Assert.True(runtime.Enabled);
        Assert.Equal("mock", runtime.Provider);
    }

    [Theory]
    [InlineData("Maps:LookupPerMinute", "0")]
    [InlineData("Maps:DirectionsPerMinute", "51")]
    [InlineData("Maps:GlobalPerMinute", "1001")]
    [InlineData("Maps:TimeoutMilliseconds", "0")]
    [InlineData("Maps:TimeoutMilliseconds", "30001")]
    public void InvalidConfiguration_IsRejected(
        string key, string value)
    {
        Assert.Throws<InvalidOperationException>(() =>
            new MapsRuntime(
                Configuration((key, value)),
                new TestEnvironment()));
    }

    [Fact]
    public async Task CallerCancellation_IsPropagated()
    {
        using var runtime = new MapsRuntime(
            Configuration(("Maps:Enabled", "true")),
            new TestEnvironment());

        using var source =
            new CancellationTokenSource();

        source.Cancel();

        var calls = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => runtime.ExecuteAsync<int>(
                token =>
                {
                    calls++;
                    return Task.FromResult(1);
                },
                source.Token));

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task InFlightCancellation_IsPropagated()
    {
        using var runtime = new MapsRuntime(
            Configuration(("Maps:Enabled", "true")),
            new TestEnvironment());

        using var source =
            new CancellationTokenSource();

        var entered = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var pending = runtime.ExecuteAsync<int>(
            async token =>
            {
                entered.SetResult(true);

                await Task.Delay(
                    Timeout.InfiniteTimeSpan, token);

                return 1;
            },
            source.Token);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));

        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => pending);
    }
}
