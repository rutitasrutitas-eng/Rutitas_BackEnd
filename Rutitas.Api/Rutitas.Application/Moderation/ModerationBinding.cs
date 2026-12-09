using System.Security.Cryptography;
using System.Text;

namespace Rutitas.Application.Moderation;

/// <summary>
/// Internal synthetic resource binding.
/// Must never be constructed from untrusted ownership claims.
/// </summary>
public sealed record ModerationBinding(
    string OwnerId,
    long SessionVersion,
    string ResourceId,
    long ContentVersion,
    ModerationContext Context,
    string ContentHash,
    string PolicyVersion)
{
    public static ModerationBinding ForText(
        string ownerId,
        long sessionVersion,
        string resourceId,
        long contentVersion,
        TextModerationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!ModerationContexts.IsText(request.Context) ||
            !ModerationTextValidation.IsValid(request.Text))
        {
            throw new ArgumentException(
                "Invalid text moderation request.");
        }

        var bytes = new UTF8Encoding(false, true)
            .GetBytes(request.Text);

        return new ModerationBinding(
            ownerId,
            sessionVersion,
            resourceId,
            contentVersion,
            request.Context,
            Convert.ToHexString(SHA256.HashData(bytes)),
            ModerationPolicy.Version);
    }

    public bool IsValid() =>
        !string.IsNullOrWhiteSpace(OwnerId) &&
        OwnerId.Length <= 128 &&
        SessionVersion >= 1 &&
        !string.IsNullOrWhiteSpace(ResourceId) &&
        ResourceId.Length <= 128 &&
        ContentVersion >= 1 &&
        (ModerationContexts.IsText(Context) ||
         ModerationContexts.IsImage(Context)) &&
        ContentHash is { Length: 64 } &&
        ContentHash.All(Uri.IsHexDigit) &&
        PolicyVersion is ModerationPolicy.Version or ModerationPolicy.AzureVersion;
}
