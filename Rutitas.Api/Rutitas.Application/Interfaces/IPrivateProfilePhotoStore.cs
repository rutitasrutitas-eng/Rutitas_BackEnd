namespace Rutitas.Application.Interfaces;

public sealed record ProfilePhotoMetadata(
    string PhotoId, DateTimeOffset UpdatedAtUtc, string ContentType, int SizeBytes);

public interface IPrivateProfilePhotoStore
{
    // Replace the active photo only if the account and session are still valid.
    // The adapter owns cleanup of superseded or orphaned private objects.
    Task<ProfilePhotoMetadata> ReplaceAsync(
        string accountId, long sessionVersion, ValidatedImage image, CancellationToken cancellationToken);
}
