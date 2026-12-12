using System.Security.Cryptography;
using Rutitas.Application.Interfaces;

namespace Rutitas.Application.Moderation;

public sealed class ImageModerationService(
    IImageContentValidator validator,
    IContentSafetyProvider provider,
    ModerationPolicy policy,
    ModerationDecisionStore store,
    TimeProvider clock)
{
    public async Task<ModerationResult> EvaluateSyntheticImageAsync(
        ImageModerationRequest request,
        string ownerId,
        long sessionVersion,
        string resourceId,
        long contentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        if (!ModerationContexts.IsImage(request.Context))
        {
            throw new ArgumentException(
                "Invalid image moderation context.");
        }

        if (request.Content.Length > 4 * 1024 * 1024)
        {
            throw new ImageContentValidationException(
                ImageValidationFailure.TooLarge);
        }

        // Independent snapshot of the exact original file.
        var original = request.Content.ToArray();

        using var budget =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        budget.CancelAfter(TimeSpan.FromSeconds(8));

        try
        {
            var validated = validator.Validate(
                original,
                request.ContentType,
                budget.Token);

            // Bind original bytes and the actual sanitized
            // bytes submitted to the synthetic provider.
            var originalHash = SHA256.HashData(original);

            var sanitizedHash = SHA256.HashData(
                validated.Content.Span);

            var combinedHash = SHA256.HashData(
                originalHash.Concat(sanitizedHash).ToArray());

            var binding = new ModerationBinding(
                ownerId,
                sessionVersion,
                resourceId,
                contentVersion,
                request.Context,
                Convert.ToHexString(combinedHash),
                policy.CurrentVersion);

            if (!binding.IsValid())
            {
                throw new ArgumentException(
                    "Invalid internal moderation binding.");
            }

            ModerationProviderResult upstream;

            try
            {
                upstream = await provider.ModerateImageAsync(
                    new ImageModerationRequest(
                        request.Context,
                        validated.Content,
                        validated.ContentType),
                    budget.Token)
                    .WaitAsync(budget.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not InvalidModerationProviderResultException)
            {
                throw new ModerationUnavailableException();
            }

            cancellationToken.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();

            var decision = policy.Evaluate(upstream);

            // A favorable provider result alone is insufficient.
            // Only the exact original synthetic fixture is eligible.
            if (policy.CurrentVersion == ModerationPolicy.Version &&
                decision == ModerationDecision.Approved &&
                !SyntheticImageFixture.IsExactApprovedFixture(
                    original,
                    request.ContentType))
            {
                decision = ModerationDecision.PendingReview;
            }

            var result = new ModerationResult(
                Guid.NewGuid(),
                decision,
                policy.CurrentVersion,
                clock.GetUtcNow());

            if (decision == ModerationDecision.Approved &&
                !store.TryRegister(result, binding))
            {
                throw new ModerationUnavailableException();
            }

            return result;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
            when (budget.IsCancellationRequested)
        {
            throw new TimeoutException(
                "Image moderation timed out.");
        }
        catch (OperationCanceledException)
        {
            throw new ModerationUnavailableException();
        }
    }
}
