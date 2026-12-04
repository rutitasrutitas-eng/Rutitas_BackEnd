using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class ContentSafetyUnicodeTests
{
    private static string EmojiText(int count) =>
        string.Concat(
            Enumerable.Repeat("\U0001F600", count));

    [Theory]
    [InlineData(1999, true)]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void UnicodeScalarLimit_IsCorrect(
        int count,
        bool expected)
    {
        Assert.Equal(
            expected,
            ModerationTextValidation.IsValid(
                EmojiText(count)));
    }

    [Fact]
    public void MalformedUnicode_IsRejected()
    {
        Assert.False(
            ModerationTextValidation.IsValid(
                "\uD800"));
    }

    [Fact]
    public void UnicodeWhitespace_IsRejected()
    {
        Assert.False(
            ModerationTextValidation.IsValid(
                "\u2003\u00A0"));
    }

    [Fact]
    public void ExactContentBinding_DoesNotNormalize()
    {
        var first = ModerationBinding.ForText(
            "synthetic-owner",
            1,
            "synthetic-resource",
            1,
            new TextModerationRequest(
                ModerationContext.Review,
                "\u00E9"));

        var second = ModerationBinding.ForText(
            "synthetic-owner",
            1,
            "synthetic-resource",
            1,
            new TextModerationRequest(
                ModerationContext.Review,
                "e\u0301"));

        Assert.NotEqual(
            first.ContentHash,
            second.ContentHash);
    }

    [Fact]
    public async Task Provider_Accepts2000UnicodeScalars()
    {
        var provider = new MockContentSafetyProvider();

        var result = await provider.ModerateTextAsync(
            new TextModerationRequest(
                ModerationContext.Review,
                EmojiText(2000)));

        Assert.Equal(
            ModerationDecision.PendingReview,
            new ModerationPolicy().Evaluate(result));
    }

    [Fact]
    public async Task Provider_Rejects2001UnicodeScalars()
    {
        var provider = new MockContentSafetyProvider();

        await Assert.ThrowsAsync<ArgumentException>(
            () => provider.ModerateTextAsync(
                new TextModerationRequest(
                    ModerationContext.Review,
                    EmojiText(2001))));
    }
}
