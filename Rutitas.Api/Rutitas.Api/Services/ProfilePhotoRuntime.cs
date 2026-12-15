using System.Threading.Tasks;
using MongoDB.Driver;
using Rutitas.Application.Interfaces;
using Rutitas.Application.Moderation;
using Rutitas.Infrastructure.Moderation;
using Rutitas.Infrastructure.Repositories;

namespace Rutitas.Api.Services;

public sealed class ProfilePhotoRuntime(
    MongoPrivateProfilePhotoStore? store, ProfilePhotoUploadService? upload, bool cleanup)
{
    internal MongoPrivateProfilePhotoStore? Store { get; } = store;
    internal ProfilePhotoUploadService? Upload { get; } = upload;
    internal bool CleanupEnabled { get; } = cleanup;

    internal static void Add(IServiceCollection services)
    {
        services.AddHttpClient("ProfilePhotos.Blob", client => client.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var enabled = configuration.GetValue<bool>("ProfilePhotos:Enabled");
            var cleanup = configuration.GetValue<bool>("ProfilePhotos:EnableCleanup");
            if (!enabled && !cleanup) return new ProfilePhotoRuntime(null, null, false);
            if (!sp.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
                throw new InvalidOperationException("Private profile photo candidate requires Testing.");

            var clients = sp.GetRequiredService<IHttpClientFactory>();
            var provider = configuration["ContentSafety:Provider"] ?? "Mock";
            var useMock = string.Equals(provider, "Mock", StringComparison.OrdinalIgnoreCase);

            // Academic local host: private photo bytes in a local folder (Testing only).
            var localStore = configuration["ProfilePhotos:LocalStore"];
            var useLocal = !string.IsNullOrWhiteSpace(localStore);

            var clientId = configuration["ProfilePhotos:Azure:ClientId"];
            if (!useMock && !useLocal && string.IsNullOrWhiteSpace(clientId))
                throw new InvalidOperationException("Private profile photo storage requires a managed identity client ID.");

            var endpoint = configuration["ProfilePhotos:Azure:Endpoint"] ?? "https://synthetic.blob.core.windows.net/";
            var container = configuration["ProfilePhotos:Azure:Container"] ?? "profile-photos-testing";

            Func<CancellationToken, Task<string>> tokenSource = useMock || useLocal
                ? _ => Task.FromResult("synthetic-token")
                : ContentSafetyAzureRegistration.CreateTokenSource(clients, clientId!, "https://storage.azure.com/");
            var blobHttp = useLocal
                ? new HttpClient(new LocalPrivatePhotoHandler(localStore!)) { Timeout = TimeSpan.FromSeconds(15) }
                : clients.CreateClient("ProfilePhotos.Blob");
            var blobs = new AzurePrivatePhotoBlobs(blobHttp, endpoint, container, tokenSource);
            var store = new MongoPrivateProfilePhotoStore(sp.GetRequiredService<IMongoDatabase>(), blobs,
                sp.GetRequiredService<TimeProvider>());
            ProfilePhotoUploadService? upload = null;
            if (enabled)
            {
                var imageService = sp.GetRequiredService<ContentSafetyRuntime>().ImageService;
                if (imageService is null)
                    throw new InvalidOperationException("Private profile photos require image moderation.");
                var validator = sp.GetService<IImageContentValidator>() ?? new SkiaImageContentValidator();
                var policy = new ModerationPolicy(useMock ? ModerationPolicy.Version : ModerationPolicy.AzureVersion);
                IContentSafetyProvider uploadProvider = sp.GetService<IContentSafetyProvider>()
                    ?? (useMock
                        ? new MockContentSafetyProvider(SyntheticImageFixture.CreateApprovedPng())
                        : ContentSafetyAzureRegistration.Create(sp, configuration));
                upload = new ProfilePhotoUploadService(validator, uploadProvider, policy, store);
            }
            return new ProfilePhotoRuntime(store, upload, cleanup);
        });
        services.AddHostedService<ProfilePhotoCleanupWorker>();
    }
}

internal sealed class ProfilePhotoCleanupWorker(
    ProfilePhotoRuntime runtime, ILogger<ProfilePhotoCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!runtime.CleanupEnabled || runtime.Store is not { } store) return;

        using var interval = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await store.DrainCleanupAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Profile photo cleanup batch failed and will be retried.");
            }
        } while (await interval.WaitForNextTickAsync(stoppingToken));
    }
}
