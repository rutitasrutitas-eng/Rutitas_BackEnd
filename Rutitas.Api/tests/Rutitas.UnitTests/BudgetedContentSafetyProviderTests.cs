using Rutitas.Api.Services;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

// The authorized Content Safety quota is cumulative, survives restarts, counts failed calls
// and fails closed once exhausted (no approval, no retry).
public sealed class BudgetedContentSafetyProviderTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"cs-budget-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    private sealed class CountingProvider : IContentSafetyProvider
    {
        public int Text { get; private set; }
        public int Image { get; private set; }
        public bool Fail { get; set; }

        private static ModerationProviderResult Clean() => new(new Dictionary<ModerationCategory, int>
        {
            [ModerationCategory.Hate] = 0, [ModerationCategory.Sexual] = 0,
            [ModerationCategory.Violence] = 0, [ModerationCategory.SelfHarm] = 0
        });

        public Task<ModerationProviderResult> ModerateTextAsync(TextModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Text++;
            return Fail ? Task.FromException<ModerationProviderResult>(new HttpRequestException()) : Task.FromResult(Clean());
        }

        public Task<ModerationProviderResult> ModerateImageAsync(ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Image++;
            return Task.FromResult(Clean());
        }
    }

    private static TextModerationRequest Text() => new(ModerationContext.Review, "synthetic");

    private static ImageModerationRequest Image() =>
        new(ModerationContext.ProfilePhoto, new byte[] { 1 }, "image/png");

    [Fact]
    public async Task TextQuota_IsEnforcedAndFailsClosed()
    {
        var inner = new CountingProvider();
        var budget = new BudgetedContentSafetyProvider(inner, _file, maxText: 2, maxImage: 0);

        await budget.ModerateTextAsync(Text());
        await budget.ModerateTextAsync(Text());
        await Assert.ThrowsAsync<ModerationUnavailableException>(() => budget.ModerateTextAsync(Text()));

        Assert.Equal(2, inner.Text); // the third request never reached the provider
        Assert.Equal((2, 0), budget.Read());
    }

    [Fact]
    public async Task Quota_SurvivesRestart()
    {
        var first = new BudgetedContentSafetyProvider(new CountingProvider(), _file, 2, 2);
        await first.ModerateTextAsync(Text());
        await first.ModerateImageAsync(Image());

        var inner = new CountingProvider();
        var restarted = new BudgetedContentSafetyProvider(inner, _file, 2, 2);
        await restarted.ModerateTextAsync(Text());
        await Assert.ThrowsAsync<ModerationUnavailableException>(() => restarted.ModerateTextAsync(Text()));
        await restarted.ModerateImageAsync(Image());
        await Assert.ThrowsAsync<ModerationUnavailableException>(() => restarted.ModerateImageAsync(Image()));

        Assert.Equal((2, 2), restarted.Read());
        Assert.Equal(1, inner.Text);
        Assert.Equal(1, inner.Image);
    }

    [Fact]
    public async Task FailedProviderCall_StillConsumesItsSlot()
    {
        var inner = new CountingProvider { Fail = true };
        var budget = new BudgetedContentSafetyProvider(inner, _file, maxText: 1, maxImage: 0);

        await Assert.ThrowsAsync<HttpRequestException>(() => budget.ModerateTextAsync(Text()));
        await Assert.ThrowsAsync<ModerationUnavailableException>(() => budget.ModerateTextAsync(Text()));
        Assert.Equal(1, inner.Text);
    }

    [Fact]
    public async Task MissingLimits_AllowNothing()
    {
        var inner = new CountingProvider();
        var budget = new BudgetedContentSafetyProvider(inner, _file, maxText: 0, maxImage: 0);

        await Assert.ThrowsAsync<ModerationUnavailableException>(() => budget.ModerateTextAsync(Text()));
        await Assert.ThrowsAsync<ModerationUnavailableException>(() => budget.ModerateImageAsync(Image()));
        Assert.Equal(0, inner.Text + inner.Image);
    }
}
