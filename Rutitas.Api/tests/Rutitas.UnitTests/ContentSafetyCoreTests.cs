using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class ContentSafetyCoreTests
{
    private readonly ModerationPolicy _policy = new();
    private readonly MockContentSafetyProvider _provider = new();

    private static Dictionary<ModerationCategory, int> Scores(
        int severity = 0) =>
        Enum.GetValues<ModerationCategory>()
            .ToDictionary(category => category, _ => severity);

    [Theory]
    [InlineData(0, ModerationDecision.Approved)]
    [InlineData(2, ModerationDecision.PendingReview)]
    [InlineData(4, ModerationDecision.Rejected)]
    [InlineData(6, ModerationDecision.Rejected)]
    public void Policy_MapsCandidateSeverity(
        int severity,
        ModerationDecision expected)
    {
        var result = new ModerationProviderResult(
            Scores(severity));

        Assert.Equal(expected, _policy.Evaluate(result));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void Policy_RejectsUnknownSeverity(int severity)
    {
        var result = new ModerationProviderResult(
            Scores(severity));

        Assert.Throws<InvalidModerationProviderResultException>(
            () => _policy.Evaluate(result));
    }

    [Fact]
    public void Policy_UsesMostRestrictiveCategory()
    {
        var scores = Scores();

        scores[ModerationCategory.Hate] = 2;
        scores[ModerationCategory.Sexual] = 6;

        Assert.Equal(
            ModerationDecision.Rejected,
            _policy.Evaluate(
                new ModerationProviderResult(scores)));
    }

    [Fact]
    public void Policy_RejectsMissingCategory()
    {
        var scores = Scores();

        scores.Remove(ModerationCategory.SelfHarm);

        Assert.Throws<InvalidModerationProviderResultException>(
            () => _policy.Evaluate(
                new ModerationProviderResult(scores)));
    }

    [Fact]
    public void Policy_RejectsUnknownCategory()
    {
        var scores = Scores();

        scores.Remove(ModerationCategory.SelfHarm);
        scores[(ModerationCategory)999] = 0;

        Assert.Throws<InvalidModerationProviderResultException>(
            () => _policy.Evaluate(
                new ModerationProviderResult(scores)));
    }

    [Fact]
    public void Policy_RejectsNullResult()
    {
        Assert.Throws<InvalidModerationProviderResultException>(
            () => _policy.Evaluate(null));
    }

    [Theory]
    [InlineData(
        "SYNTHETIC_TEXT_ALLOW_001",
        ModerationDecision.Approved)]
    [InlineData(
        "SYNTHETIC_TEXT_REVIEW_001",
        ModerationDecision.PendingReview)]
    [InlineData(
        "SYNTHETIC_TEXT_REJECT_001",
        ModerationDecision.Rejected)]
    [InlineData(
        "Unknown synthetic fixture",
        ModerationDecision.PendingReview)]
    public async Task Mock_TextFixtureProducesExpectedDecision(
        string text,
        ModerationDecision expected)
    {
        var result = await _provider.ModerateTextAsync(
            new TextModerationRequest(
                ModerationContext.Review, text));

        Assert.Equal(expected, _policy.Evaluate(result));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Mock_RejectsEmptyText(string text)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateTextAsync(
                new TextModerationRequest(
                    ModerationContext.Review, text)));
    }

    [Fact]
    public async Task Mock_RejectsOversizedText()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateTextAsync(
                new TextModerationRequest(
                    ModerationContext.Review,
                    new string('x', 2001))));
    }

    [Fact]
    public async Task Mock_RejectsWrongTextContext()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateTextAsync(
                new TextModerationRequest(
                    ModerationContext.ProfilePhoto,
                    "SYNTHETIC_TEXT_ALLOW_001")));
    }

    [Fact]
    public async Task Mock_PropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _provider.ModerateTextAsync(
                new TextModerationRequest(
                    ModerationContext.Review,
                    "SYNTHETIC_TEXT_ALLOW_001"),
                cancellation.Token));
    }

    [Fact]
    public async Task Mock_ImageIsDeterministicAndNeverApproved()
    {
        // Provider-level synthetic bytes.
        // Not an actual valid image or image decoder test.
        var request = new ImageModerationRequest(
            ModerationContext.ProfilePhoto,
            new byte[] { 1, 2, 3, 4 },
            "image/png");

        var first = _policy.Evaluate(
            await _provider.ModerateImageAsync(request));

        var second = _policy.Evaluate(
            await _provider.ModerateImageAsync(request));

        Assert.Equal(first, second);

        Assert.NotEqual(
            ModerationDecision.Approved, first);
    }

    [Fact]
    public async Task Mock_RejectsUnsupportedImageType()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateImageAsync(
                new ImageModerationRequest(
                    ModerationContext.ProfilePhoto,
                    new byte[] { 1, 2, 3 },
                    "image/gif")));
    }

    [Fact]
    public async Task Mock_RejectsOversizedImage()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateImageAsync(
                new ImageModerationRequest(
                    ModerationContext.ProfilePhoto,
                    new byte[4 * 1024 * 1024 + 1],
                    "image/png")));
    }

    [Fact]
    public async Task Mock_RejectsWrongImageContext()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _provider.ModerateImageAsync(
                new ImageModerationRequest(
                    ModerationContext.Review,
                    new byte[] { 1, 2, 3 },
                    "image/png")));
    }

    [Fact]
    public async Task Mock_ImagePropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _provider.ModerateImageAsync(
                new ImageModerationRequest(
                    ModerationContext.ProfilePhoto,
                    new byte[] { 1, 2, 3 },
                    "image/png"),
                cancellation.Token));
    }
}
