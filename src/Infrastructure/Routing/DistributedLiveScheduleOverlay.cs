using Microsoft.Extensions.Logging;
using TransitRouting.Domain.Routing;

namespace TransitRouting.Infrastructure.Routing;

/// <summary>
/// Fachada de overlay en vivo para múltiples réplicas.
/// - Escrituras: van directo al almacén compartido (Redis) para que todas las
///   réplicas vean el mismo estado de retrasos/bloqueos.
/// - Lecturas: se resuelven contra el almacén compartido con fallback a la
///   caché local (InMemory) cuando Redis no está disponible, garantizando
///   degradación elegante en despliegues on-premise sin Redis.
/// </summary>
public sealed class DistributedLiveScheduleOverlay(
    ILiveScheduleOverlay shared,
    InMemoryLiveScheduleOverlay localFallback,
    ILogger<DistributedLiveScheduleOverlay>? logger = null) : ILiveScheduleOverlay
{
    private int _sharedReadFailures;

    public void SetDelay(string tripId, int stopSequence, int delaySeconds)
    {
        localFallback.SetDelay(tripId, stopSequence, delaySeconds);
        try
        {
            shared.SetDelay(tripId, stopSequence, delaySeconds);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "No se pudo publicar retraso en el overlay compartido (trip={Trip}, seq={Seq}).", tripId, stopSequence);
        }
    }

    public void SetSegmentBlockedOrDeviated(string tripId, string stopId, bool isBlocked)
    {
        localFallback.SetSegmentBlockedOrDeviated(tripId, stopId, isBlocked);
        try
        {
            shared.SetSegmentBlockedOrDeviated(tripId, stopId, isBlocked);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "No se pudo publicar bloqueo en el overlay compartido (trip={Trip}, stop={Stop}).", tripId, stopId);
        }
    }

    public int GetDelaySeconds(string tripId, int stopSequence)
    {
        if (SharedReadsHealthy)
        {
            try
            {
                return shared.GetDelaySeconds(tripId, stopSequence);
            }
            catch (Exception ex)
            {
                DegradeToLocal(ex, "GetDelaySeconds");
            }
        }

        return localFallback.GetDelaySeconds(tripId, stopSequence);
    }

    public bool IsSegmentBlockedOrDeviated(string tripId, string stopId)
    {
        if (SharedReadsHealthy)
        {
            try
            {
                return shared.IsSegmentBlockedOrDeviated(tripId, stopId);
            }
            catch (Exception ex)
            {
                DegradeToLocal(ex, "IsSegmentBlockedOrDeviated");
            }
        }

        return localFallback.IsSegmentBlockedOrDeviated(tripId, stopId);
    }

    private bool SharedReadsHealthy => Volatile.Read(ref _sharedReadFailures) < 5;

    private void DegradeToLocal(Exception ex, string operation)
    {
        int failures = Interlocked.Increment(ref _sharedReadFailures);
        if (failures == 5 || failures % 100 == 0)
        {
            logger?.LogWarning(ex,
                "Overlay compartido no disponible en {Operation} ({Failures} fallos). Usando caché local hasta recuperación.",
                operation, failures);
        }
    }
}
