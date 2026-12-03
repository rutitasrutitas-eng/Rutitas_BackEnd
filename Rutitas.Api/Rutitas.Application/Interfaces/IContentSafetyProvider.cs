using Rutitas.Application.Moderation;

namespace Rutitas.Application.Interfaces;

public interface IContentSafetyProvider
{
    Task<ModerationProviderResult> ModerateTextAsync(
        TextModerationRequest request,
        CancellationToken cancellationToken = default);

    Task<ModerationProviderResult> ModerateImageAsync(
        ImageModerationRequest request,
        CancellationToken cancellationToken = default);
}
