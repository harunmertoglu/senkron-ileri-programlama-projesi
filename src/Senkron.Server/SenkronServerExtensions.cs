using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Senkron.Shared.Contracts;
using Senkron.Shared.Models;

namespace Senkron.Server;

public static class SenkronServerExtensions
{
    public static IServiceCollection AddSenkronServer(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<DeviceRegistry>();
        services.AddSingleton<PolicyDispatcher>();
        services.AddSignalR();
        return services;
    }

    public static IEndpointRouteBuilder MapSenkronServer(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(SenkronRoutes.HealthEndpoint, () => Results.Ok(new { status = "ok" }));
        endpoints.MapPost(SenkronRoutes.PairEndpoint, (HttpContext context, PairingRequest request, DeviceRegistry registry) =>
        {
            if (!context.Request.IsHttps)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var pairing = registry.TryPair(request);
            return pairing is null ? Results.Unauthorized() : Results.Ok(pairing);
        });
        endpoints.MapHub<ManagementHub>(SenkronRoutes.HubPath);
        return endpoints;
    }
}
