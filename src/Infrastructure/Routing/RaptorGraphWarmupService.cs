using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TransitRouting.Application.Routing;

namespace TransitRouting.Infrastructure.Routing;

public sealed class RaptorGraphWarmupService(
    IRaptorGraphProvider graphProvider,
    ILogger<RaptorGraphWarmupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            logger.LogInformation("Cargando grafo RAPTOR y matriz de transbordos en memoria...");
            await graphProvider.ReloadAsync(stoppingToken);
            logger.LogInformation("Grafo RAPTOR cargado a las {LoadedAt}", graphProvider.Current.LoadedAt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "No se pudo realizar la carga inicial del grafo RAPTOR.");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await graphProvider.ReloadAsync(stoppingToken);
            logger.LogInformation("Grafo RAPTOR actualizado a las {LoadedAt}", graphProvider.Current.LoadedAt);
        }
    }
}
