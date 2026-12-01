using Rutitas.Api.Services;
using Xunit;

namespace Rutitas.UnitTests;

[Collection("Content Safety Exclusive Concurrency")]
public sealed class ContentSafetyRuntimeTests
{
    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Runtime_DisabledDoesNotCreateService(
        string environment)
    {
        var runtime = ContentSafetyRuntime.Create(
            false,
            environment,
            null,
            TimeProvider.System);

        Assert.False(runtime.Enabled);
        Assert.Null(runtime.Service);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Runtime_RejectsActivationOutsideTesting(
        string environment)
    {
        Assert.Throws<InvalidOperationException>(() =>
            ContentSafetyRuntime.Create(
                true,
                environment,
                "Mock",
                TimeProvider.System));
    }

    [Theory]
    [InlineData("Azure")]
    [InlineData("Unknown")]
    [InlineData("")]
    public void Runtime_RejectsUnsupportedProvider(
        string provider)
    {
        Assert.Throws<InvalidOperationException>(() =>
            ContentSafetyRuntime.Create(
                true,
                "Testing",
                provider,
                TimeProvider.System));
    }

    [Fact]
    public void Runtime_TestingCanEnableMock()
    {
        var runtime = ContentSafetyRuntime.Create(
            true,
            "Testing",
            "Mock",
            TimeProvider.System);

        Assert.True(runtime.Enabled);
        Assert.NotNull(runtime.Service);
    }
}
