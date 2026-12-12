using MongoDB.Driver;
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
            var clientId = configuration["ProfilePhotos:Azure:ClientId"];
            if (string.IsNullOrWhiteSpace(clientId))
                throw new InvalidOperationException("Private profile photo storage requires a managed identity client ID.");
            var blobs = new AzurePrivatePhotoBlobs(clients.CreateClient("ProfilePhotos.Blob"),
                configuration["ProfilePhotos:Azure:Endpoint"] ?? string.Empty,
                configuration["ProfilePhotos:Azure:Container"] ?? string.Empty,
                ContentSafetyAzureRegistration.CreateTokenSource(clients, clientId, "https://storage.azure.com/"));
            var store = new MongoPrivateProfilePhotoStore(sp.GetRequiredService<IMongoDatabase>(), blobs,
                sp.GetRequiredService<TimeProvider>());
            ProfilePhotoUploadService? upload = null;
            if (enabled)
            {
                if (configuration["ContentSafety:Provider"] != "Azure"
                    || sp.GetRequiredService<ContentSafetyRuntime>().ImageService is null)
                    throw new InvalidOperationException("Private profile photos require Azure image moderation.");
                upload = new ProfilePhotoUploadService(new SkiaImageContentValidator(),
                    ContentSafetyAzureRegistration.Create(sp, configuration),
                    new ModerationPolicy(ModerationPolicy.AzureVersion), store);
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
