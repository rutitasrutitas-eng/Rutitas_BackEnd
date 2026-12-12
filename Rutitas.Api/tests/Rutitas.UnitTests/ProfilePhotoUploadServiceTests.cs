using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class ProfilePhotoUploadServiceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(-1)]
    public async Task OnlyApprovedNormalizedBytesReachPrivateStorage(int severity)
    {
        var provider = new Provider(severity);
        var store = new Store();
        var service = new ProfilePhotoUploadService(new Validator(), provider, new ModerationPolicy(), store);

        if (severity is 2 or -1)
        {
            await Assert.ThrowsAsync<ModerationUnavailableException>(() =>
                service.UploadAsync("owner", 2, new byte[] { 1 }, "image/png"));
        }
        else
        {
            var result = await service.UploadAsync("owner", 2, new byte[] { 1 }, "image/png");
            Assert.Equal(severity == 0 ? "photo" : null, result?.PhotoId);
        }

        var moderated = Assert.IsType<ImageModerationRequest>(provider.Request);
        Assert.Equal(ModerationContext.ProfilePhoto, moderated.Context);
        Assert.Equal(new byte[] { 2 }, moderated.Content.ToArray());
        if (severity == 0)
        {
            var saved = Assert.IsType<ValidatedImage>(store.Image);
            Assert.Equal(moderated.Content.ToArray(), saved.Content.ToArray());
            Assert.Equal(moderated.ContentType, saved.ContentType);
            Assert.Equal("owner", store.Account);
            Assert.Equal(2L, store.SessionVersion);
        }
        else
        {
            Assert.Null(store.Image);
        }
    }

    private sealed class Validator : IImageContentValidator
    {
        public ValidatedImage Validate(ReadOnlyMemory<byte> content, string contentType,
            CancellationToken cancellationToken = default) =>
            new(new byte[] { 2 }, "image/png", 1, 1);
    }

    private sealed class Provider(int severity) : IContentSafetyProvider
    {
        public ImageModerationRequest? Request { get; private set; }

        public Task<ModerationProviderResult> ModerateImageAsync(ImageModerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return severity < 0
                ? Task.FromException<ModerationProviderResult>(new TimeoutException())
                : Task.FromResult(new ModerationProviderResult(
                    Enum.GetValues<ModerationCategory>().ToDictionary(category => category, _ => severity)));
        }

        public Task<ModerationProviderResult> ModerateTextAsync(TextModerationRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class Store : IPrivateProfilePhotoStore
    {
        public ValidatedImage? Image { get; private set; }
        public string? Account { get; private set; }
        public long SessionVersion { get; private set; }

        public Task<ProfilePhotoMetadata> ReplaceAsync(string accountId, long sessionVersion,
            ValidatedImage image, CancellationToken cancellationToken)
        {
            Image = image;
            Account = accountId;
            SessionVersion = sessionVersion;
            return Task.FromResult(new ProfilePhotoMetadata("photo", DateTimeOffset.UnixEpoch,
                image.ContentType, image.Content.Length));
        }
    }
}
