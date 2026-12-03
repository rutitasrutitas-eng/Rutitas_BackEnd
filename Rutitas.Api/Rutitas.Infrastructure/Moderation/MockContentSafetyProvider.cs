using System.Collections.ObjectModel;
using System.Security.Cryptography;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;

namespace Rutitas.Infrastructure.Moderation;

/// <summary>
/// Deterministic synthetic fixture provider.
/// Not an AI classifier and not suitable for production.
/// </summary>
public sealed class MockContentSafetyProvider
    : IContentSafetyProvider
{
    private readonly byte[]? _approvedImageDigest;

    public MockContentSafetyProvider(
        ReadOnlyMemory<byte> approvedImage = default)
    {
        if (!approvedImage.IsEmpty)
        {
            _approvedImageDigest =
                SHA256.HashData(approvedImage.Span);
        }
    }

    public Task<ModerationProviderResult> ModerateTextAsync(
        TextModerationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(request);

        if (!ModerationContexts.IsText(request.Context) ||
            !ModerationTextValidation.IsValid(request.Text))
        {
            throw new ArgumentException(
                "Invalid synthetic text request.");
        }

        // Only explicit synthetic fixtures can be approved.
        // Unknown text must never receive automatic approval.
        var severity = request.Text switch
        {
            "SYNTHETIC_TEXT_ALLOW_001" => 0,
            "SYNTHETIC_TEXT_REVIEW_001" => 2,
            "SYNTHETIC_TEXT_REJECT_001" => 4,
            _ => 2
        };

        return Task.FromResult(CreateResult(severity));
    }

    public Task<ModerationProviderResult> ModerateImageAsync(
        ImageModerationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(request);

        if (!ModerationContexts.IsImage(request.Context) ||
            request.Content.IsEmpty ||
            request.Content.Length > 4 * 1024 * 1024 ||
            request.ContentType is not ("image/jpeg" or "image/png"))
        {
            throw new ArgumentException(
                "Invalid synthetic image request.");
        }

        // Deterministic fingerprint for synthetic fixture testing.
        // No actual visual or semantic classification is performed.
        var digest = SHA256.HashData(request.Content.Span);

        // Only the sanitized synthetic fixture can
        // receive a favorable result from this provider.
        var isApprovedFixture =
            request.ContentType == "image/png" &&
            _approvedImageDigest is not null &&
            CryptographicOperations.FixedTimeEquals(
                digest,
                _approvedImageDigest);

        var severity = isApprovedFixture
            ? 0
            : digest[0] % 2 == 0 ? 2 : 4;

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(CreateResult(severity));
    }

    private static ModerationProviderResult CreateResult(
        int severity)
    {
        var categories = new Dictionary<ModerationCategory, int>
        {
            [ModerationCategory.Hate] = 0,
            [ModerationCategory.Sexual] = 0,
            [ModerationCategory.Violence] = severity,
            [ModerationCategory.SelfHarm] = 0
        };

        return new ModerationProviderResult(
            new ReadOnlyDictionary<ModerationCategory, int>(
                categories));
    }
}
