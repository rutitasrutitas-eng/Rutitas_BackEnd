using System.Text.Json;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;

namespace Rutitas.Api.Services;

// Enforces the cumulative Content Safety quota authorized by Security (e.g. 20 text and
// 2 image requests). Each request is counted before it is sent, so a provider error still
// consumes its slot and nothing is ever retried automatically. The counter is persisted in a
// local file outside the repository so restarts do not reset it. When the quota is exhausted
// the call fails closed (ModerationUnavailableException -> 503), never approving content.
public sealed class BudgetedContentSafetyProvider(
    IContentSafetyProvider inner, string counterFile, int maxText, int maxImage)
    : IContentSafetyProvider
{
    private static readonly object FileLock = new();

    private sealed record Usage(int Text, int Image);

    public Task<ModerationProviderResult> ModerateTextAsync(
        TextModerationRequest request, CancellationToken cancellationToken = default)
    {
        Reserve(image: false);
        return inner.ModerateTextAsync(request, cancellationToken);
    }

    public Task<ModerationProviderResult> ModerateImageAsync(
        ImageModerationRequest request, CancellationToken cancellationToken = default)
    {
        Reserve(image: true);
        return inner.ModerateImageAsync(request, cancellationToken);
    }

    // Current usage, for the evidence report (no content, only counts).
    public (int Text, int Image) Read()
    {
        lock (FileLock)
        {
            var usage = Load();
            return (usage.Text, usage.Image);
        }
    }

    private void Reserve(bool image)
    {
        lock (FileLock)
        {
            var usage = Load();
            if (image ? usage.Image >= maxImage : usage.Text >= maxText)
                throw new ModerationUnavailableException();

            var next = image ? usage with { Image = usage.Image + 1 } : usage with { Text = usage.Text + 1 };
            var temporary = counterFile + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(next));
            File.Move(temporary, counterFile, overwrite: true);
        }
    }

    private Usage Load()
    {
        try
        {
            return File.Exists(counterFile)
                ? JsonSerializer.Deserialize<Usage>(File.ReadAllText(counterFile)) ?? new Usage(0, 0)
                : new Usage(0, 0);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // An unreadable counter must not reopen the quota.
            throw new ModerationUnavailableException();
        }
    }
}
