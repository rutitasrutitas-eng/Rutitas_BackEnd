using Microsoft.AspNetCore.Http.Features;
using Rutitas.Application.Maps;
using Rutitas.Infrastructure.Maps;

namespace Rutitas.Api.Maps;

public static class MapsRegistration
{
    public static void Add(
        IServiceCollection services,
        IConfiguration configuration)
    {
        var provider = MapsProviders.Resolve(
            configuration["Maps:Provider"]);

        if (provider == MapsProviders.AzureMaps)
        {
            MapsRuntime.ReadAccountId(configuration);

            services.AddHttpClient(
                    AzureMapsProvider.ClientName)
                .ConfigureHttpClient(client =>
                    client.Timeout =
                        Timeout.InfiniteTimeSpan)
                .ConfigurePrimaryHttpMessageHandler(
                    () => new SocketsHttpHandler
                    {
                        AllowAutoRedirect = false
                    });

            services.AddSingleton<IMapsProvider>(
                sp =>
                {
                    var http =
                        sp.GetRequiredService<
                                IHttpClientFactory>()
                            .CreateClient(
                                AzureMapsProvider.ClientName);

                    return new AzureMapsProvider(
                        http,
                        _ => ValueTask.FromResult(
                            AccessToken(configuration)),
                        MapsRuntime.ReadAccountId(
                            configuration),
                        sp.GetRequiredService<
                            TimeProvider>());
                });
        }
        else
        {
            services.AddSingleton<
                IMapsProvider, MockMapsProvider>();
        }

        services.AddSingleton<MapsRuntime>();

        MapsPrivacyLoggerFactory.Add(services);
    }

    private static string AccessToken(
        IConfiguration configuration) =>
        configuration["Maps:Azure:AccessToken"] ??
        Environment.GetEnvironmentVariable(
            "AZURE_MAPS_ACCESS_TOKEN") ??
        string.Empty;

    public static void Use(
        WebApplication app)
    {
        MapsPrivacyLoggerFactory.Use(app);

        app.UseWhen(
            context => context.Request.Path
                .StartsWithSegments("/api/v1/maps"),
            branch =>
            {
                branch.Use(async (context, next) =>
                {
                    context.Response.Headers.CacheControl =
                        "no-store";

                    if (HttpMethods.IsPost(context.Request.Method) &&
                        string.Equals(context.Request.Path.Value?.TrimEnd('/'),
                            "/api/v1/maps/directions", StringComparison.OrdinalIgnoreCase))
                    {
                        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
                        if (feature is { IsReadOnly: false })
                        {
                            feature.MaxRequestBodySize = Math.Min(
                                feature.MaxRequestBodySize ?? long.MaxValue,
                                MapsRequestReader.MaxBodyBytes);
                        }
                        else if (feature is { IsReadOnly: true } &&
                                 (feature.MaxRequestBodySize is null ||
                                  feature.MaxRequestBodySize > MapsRequestReader.MaxBodyBytes))
                        {
                            await Results.Problem(statusCode: 400,
                                title: "Invalid maps request.").ExecuteAsync(context);
                            return;
                        }
                    }

                    // The bounded JSON reader remains mandatory, including TestServer
                    // or hosts that do not expose a transport body-size feature.
                    await next(context);
                });

                branch.UseStatusCodePages(
                    async statusContext =>
                    {
                        var context =
                            statusContext.HttpContext;

                        var status =
                            context.Response.StatusCode;

                        await Results.Problem(
                            statusCode: status,
                            title: status switch
                            {
                                401 => "Unauthorized.",
                                403 => "Forbidden.",
                                404 => "Not found.",
                                413 => "Maps request body too large.",
                                _ => "Maps request failed."
                            })
                            .ExecuteAsync(context);
                    });
            });
    }
}
