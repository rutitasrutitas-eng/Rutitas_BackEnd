using System.Security.Cryptography;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

[Collection("Content Safety Exclusive Concurrency")]
public sealed class ContentSafetyImageDecisionTests
{
    private const string Owner = "synthetic-owner";
    private const string Resource = "synthetic-resource";

    [Fact]
    public async Task ExactFixture_IsApprovedAndConsumedOnce()
    {
        var clock = TimeProvider.System;

        var validator =
            new SkiaImageContentValidator();

        var original =
            SyntheticImageFixture.CreateApprovedPng();

        var sanitized = validator.Validate(
            original,
            "image/png");

        var store = new ModerationDecisionStore(
            clock,
            TimeSpan.FromMinutes(2),
            100);

        var service = new ImageModerationService(
            validator,
            new MockContentSafetyProvider(
                sanitized.Content),
            new ModerationPolicy(),
            store,
            clock);

        var result =
            await service.EvaluateSyntheticImageAsync(
                new ImageModerationRequest(
                    ModerationContext.ProfilePhoto,
                    original,
                    "image/png"),
                Owner,
                1,
                Resource,
                1);

        Assert.Equal(
            ModerationDecision.Approved,
            result.Decision);

        var originalHash =
            SHA256.HashData(original);

        var sanitizedHash =
            SHA256.HashData(sanitized.Content.Span);

        var combinedHash =
            Convert.ToHexString(
                SHA256.HashData(
                    originalHash
                        .Concat(sanitizedHash)
                        .ToArray()));

        var binding = new ModerationBinding(
            Owner,
            1,
            Resource,
            1,
            ModerationContext.ProfilePhoto,
            combinedHash,
            ModerationPolicy.Version);

        Assert.False(
            store.TryConsume(
                result.ModerationId,
                binding with
                {
                    OwnerId = "another-synthetic-owner"
                }));

        Assert.False(
            store.TryConsume(
                result.ModerationId,
                binding with
                {
                    ContentVersion = 2
                }));

        Assert.True(
            store.TryConsume(
                result.ModerationId,
                binding));

        Assert.False(
            store.TryConsume(
                result.ModerationId,
                binding));
    }

    [Fact]
    public async Task ReencodedFixture_IsNotOriginalFixture()
    {
        var clock = TimeProvider.System;

        var validator =
            new SkiaImageContentValidator();

        var original =
            SyntheticImageFixture.CreateApprovedPng();

        var sanitized = validator.Validate(
            original,
            "image/png");

        Assert.False(
            original.AsSpan().SequenceEqual(
                sanitized.Content.Span));

        var service = new ImageModerationService(
            validator,
            new MockContentSafetyProvider(
                sanitized.Content),
            new ModerationPolicy(),
            new ModerationDecisionStore(
                clock,
                TimeSpan.FromMinutes(2),
                100),
            clock);

        var result =
            await service.EvaluateSyntheticImageAsync(
                new ImageModerationRequest(
                    ModerationContext.ProfilePhoto,
                    sanitized.Content,
                    "image/png"),
                Owner,
                1,
                Resource,
                1);

        Assert.NotEqual(
            ModerationDecision.Approved,
            result.Decision);
    }

    [Fact]
    public void ModifiedFixture_IsNotEligible()
    {
        var original =
            SyntheticImageFixture.CreateApprovedPng();

        original[20] ^= 1;

        Assert.False(
            SyntheticImageFixture.IsExactApprovedFixture(
                original,
                "image/png"));
    }

    [Fact]
    public void IncorrectMimeType_IsNotEligible()
    {
        Assert.False(
            SyntheticImageFixture.IsExactApprovedFixture(
                SyntheticImageFixture.CreateApprovedPng(),
                "image/jpeg"));
    }
}
