namespace Rutitas.Application.Moderation;

public sealed class ModerationPolicy(string version = ModerationPolicy.Version)
{
    public const string Version = "mock-candidate-v1";
    public const string AzureVersion = "azure-candidate-v1";
    public string CurrentVersion { get; } = version;

    private static readonly ModerationCategory[] RequiredCategories =
        Enum.GetValues<ModerationCategory>();

    public ModerationDecision Evaluate(
        ModerationProviderResult? result)
    {
        if (result?.Severities is null ||
            result.Severities.Count != RequiredCategories.Length)
        {
            throw new InvalidModerationProviderResultException();
        }

        var highestSeverity = 0;

        foreach (var category in RequiredCategories)
        {
            if (!result.Severities.TryGetValue(
                    category, out var severity))
            {
                throw new InvalidModerationProviderResultException();
            }

            if (severity is not (0 or 2 or 4 or 6))
            {
                throw new InvalidModerationProviderResultException();
            }

            highestSeverity = Math.Max(
                highestSeverity, severity);
        }

        return highestSeverity switch
        {
            0 => ModerationDecision.Approved,
            2 => ModerationDecision.PendingReview,
            4 or 6 => ModerationDecision.Rejected,

            _ => throw new InvalidModerationProviderResultException()
        };
    }
}
