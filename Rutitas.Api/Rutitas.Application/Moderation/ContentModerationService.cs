using Rutitas.Application.Interfaces;

namespace Rutitas.Application.Moderation;

public sealed class ModerationUnavailableException
    : Exception
{
    public ModerationUnavailableException()
        : base("Moderation unavailable.")
    {
    }
}

public sealed class ContentModerationService
{
    private readonly IContentSafetyProvider _provider;
    private readonly ModerationPolicy _policy;
    private readonly ModerationDecisionStore _store;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _timeout;

    public ContentModerationService(
        IContentSafetyProvider provider,
        ModerationPolicy policy,
        ModerationDecisionStore store,
        TimeProvider clock,
        TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);

        if (timeout <= TimeSpan.Zero ||
            timeout > TimeSpan.FromSeconds(8))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout));
        }

        _provider = provider;
        _policy = policy;
        _store = store;
        _clock = clock;
        _timeout = timeout;
    }

    public async Task<ModerationResult> EvaluateSyntheticTextAsync(
        TextModerationRequest request,
        string ownerId,
        long sessionVersion,
        string resourceId,
        long contentVersion,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var binding = ModerationBinding.ForText(
            ownerId,
            sessionVersion,
            resourceId,
            contentVersion,
            request) with { PolicyVersion = _policy.CurrentVersion };

        if (!binding.IsValid())
        {
            throw new ArgumentException(
                "Invalid internal moderation binding.");
        }

        var providerResult = await ModerateWithBudgetAsync(
            request, cancellationToken).ConfigureAwait(false);

        var decision = _policy.Evaluate(providerResult);

        var result = new ModerationResult(
            Guid.NewGuid(),
            decision,
            _policy.CurrentVersion,
            _clock.GetUtcNow());

        if (decision == ModerationDecision.Approved &&
            !_store.TryRegister(result, binding))
        {
            throw new ModerationUnavailableException();
        }

        return result;
    }

    // Server-side gate for business writes (RF-CS-05, RNF-CS-10). It
    // returns only the policy decision: no binding is registered and the
    // text is never stored or logged. The caller persists nothing unless
    // the decision is Approved.
    public async Task<ModerationDecision> EvaluateWriteTextAsync(
        TextModerationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!ModerationContexts.IsText(request.Context) ||
            !ModerationTextValidation.IsValid(request.Text))
        {
            throw new ArgumentException(
                "Invalid write moderation request.");
        }

        var providerResult = await ModerateWithBudgetAsync(
            request, cancellationToken).ConfigureAwait(false);

        return _policy.Evaluate(providerResult);
    }

    private async Task<ModerationProviderResult> ModerateWithBudgetAsync(
        TextModerationRequest request,
        CancellationToken cancellationToken)
    {
        using var budget =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        budget.CancelAfter(_timeout);

        ModerationProviderResult providerResult;

        try
        {
            providerResult = await _provider
                .ModerateTextAsync(request, budget.Token)
                .WaitAsync(budget.Token)
                .ConfigureAwait(false);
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
                "Moderation evaluation timed out.");
        }
        catch (Exception ex) when (ex is not InvalidModerationProviderResultException)
        {
            throw new ModerationUnavailableException();
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (budget.IsCancellationRequested)
        {
            throw new TimeoutException(
                "Moderation evaluation timed out.");
        }

        return providerResult;
    }
}
