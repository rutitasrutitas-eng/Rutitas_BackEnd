using Rutitas.Application.Moderation;
using Rutitas.Application.Interfaces;
using Rutitas.Infrastructure.Moderation;

namespace Rutitas.Api.Services;

public sealed class ContentSafetyRuntime
{
    // Evaluate only once per process, and only when
    // the enabled Testing runtime needs the default Mock.
    private static readonly Lazy<ValidatedImage> ApprovedFixture =
        new(
            () => new SkiaImageContentValidator()
                .ValidateStartupFixture(),
            System.Threading.LazyThreadSafetyMode
                .ExecutionAndPublication);
    private ContentSafetyRuntime(
        ContentModerationService? service,
        ImageModerationService? imageService = null)
    {
        Service = service;
        ImageService = imageService;
    }

    public ContentModerationService? Service { get; }

    public ImageModerationService? ImageService { get; }

    public bool Enabled => Service is not null;

    public static ContentSafetyRuntime Create(
        bool enabled,
        string environmentName,
        string? provider,
        TimeProvider clock,
        IContentSafetyProvider? syntheticProvider = null)
    {
        ArgumentNullException.ThrowIfNull(clock);

        if (syntheticProvider is not null &&
            !string.Equals(
                environmentName,
                "Testing",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Synthetic provider override is restricted to Testing.");
        }

        if (!enabled)
        {
            return new ContentSafetyRuntime(null);
        }

        if (!string.Equals(
                environmentName,
                "Testing",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Content Safety Mock is restricted to Testing.");
        }

        if (provider is not null &&
            !string.Equals(
                provider,
                "Mock",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Only Mock Content Safety is supported.");
        }

        var store = new ModerationDecisionStore(
            clock,
            TimeSpan.FromMinutes(2),
            1000);

        var validator = new SkiaImageContentValidator();

        var providerInstance =
            syntheticProvider ??
            new MockContentSafetyProvider(
                ApprovedFixture.Value.Content);

        var service = new ContentModerationService(
            providerInstance,
            new ModerationPolicy(),
            store,
            clock,
            TimeSpan.FromSeconds(8));

        var imageService = new ImageModerationService(
            validator,
            providerInstance,
            new ModerationPolicy(),
            store,
            clock);

        return new ContentSafetyRuntime(
            service,
            imageService);
    }
}
