using Rutitas.Application.Maps;
using Rutitas.Infrastructure.Maps;

namespace Rutitas.Api.Maps;

public static class MapsRegistration
{
    public static void Add(
        IServiceCollection services)
    {
        services.AddSingleton<
            IMapsProvider, MockMapsProvider>();

        services.AddSingleton<MapsRuntime>();
    }

    public static void Use(
        WebApplication app)
    {
        app.UseWhen(
            context => context.Request.Path
                .StartsWithSegments("/api/v1/maps"),
            branch =>
            {
                branch.Use(async (context, next) =>
                {
                    context.Response.Headers.CacheControl =
                        "no-store";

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
                                _ => "Maps request failed."
                            })
                            .ExecuteAsync(context);
                    });
            });
    }
}
