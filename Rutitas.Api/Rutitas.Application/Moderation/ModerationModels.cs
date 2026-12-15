namespace Rutitas.Application.Moderation;

public enum ModerationContext
{
    ProfileDescription = 1,
    VehicleDescription = 2,
    Review = 3,
    ProfilePhoto = 4,
    VehiclePhoto = 5,
    // Place names of a new publication (origin, destination, pickup points).
    PublicationText = 6
}

public enum ModerationDecision
{
    PendingReview = 0,
    Approved = 1,
    Rejected = 2
}

public enum ModerationCategory
{
    Hate = 1,
    Sexual = 2,
    Violence = 3,
    SelfHarm = 4
}

public sealed record TextModerationRequest(
    ModerationContext Context,
    string Text);

public sealed record ImageModerationRequest(
    ModerationContext Context,
    ReadOnlyMemory<byte> Content,
    string ContentType);

public sealed record ModerationProviderResult(
    IReadOnlyDictionary<ModerationCategory, int> Severities);

public sealed record ModerationResult(
    Guid ModerationId,
    ModerationDecision Decision,
    string PolicyVersion,
    DateTimeOffset EvaluatedAtUtc);

public sealed class InvalidModerationProviderResultException
    : Exception
{
    public InvalidModerationProviderResultException()
        : base("Invalid moderation provider result.")
    {
    }
}

public static class ModerationContexts
{
    public static bool IsText(ModerationContext context) =>
        context is ModerationContext.ProfileDescription
            or ModerationContext.VehicleDescription
            or ModerationContext.Review
            or ModerationContext.PublicationText;

    public static bool IsImage(ModerationContext context) =>
        context is ModerationContext.ProfilePhoto
            or ModerationContext.VehiclePhoto;
}
