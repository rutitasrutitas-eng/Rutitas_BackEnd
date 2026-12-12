using Rutitas.Application.Interfaces;

namespace Rutitas.Application.Moderation;

public sealed class ProfilePhotoUploadService(
    IImageContentValidator validator,
    IContentSafetyProvider provider,
    ModerationPolicy policy,
    IPrivateProfilePhotoStore store)
{
    public async Task<ProfilePhotoMetadata?> UploadAsync(
        string accountId, long sessionVersion, ReadOnlyMemory<byte> content, string contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentOutOfRangeException.ThrowIfLessThan(sessionVersion, 1);
        cancellationToken.ThrowIfCancellationRequested();

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(8));
        ModerationDecision decision;
        ValidatedImage image;
        try
        {
            image = validator.Validate(content, contentType, budget.Token);
            var result = await provider.ModerateImageAsync(
                new ImageModerationRequest(ModerationContext.ProfilePhoto, image.Content, image.ContentType),
                budget.Token).WaitAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            decision = policy.Evaluate(result);
        }
        catch (Exception ex) when (ex is not ImageContentValidationException
            && !cancellationToken.IsCancellationRequested)
        {
            throw new ModerationUnavailableException();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (decision == ModerationDecision.Rejected)
            return null;
        if (decision != ModerationDecision.Approved)
            throw new ModerationUnavailableException();

        return await store.ReplaceAsync(accountId, sessionVersion, image, cancellationToken);
    }
}
