namespace TransitRouting.Domain.Routing;

/// <summary>
/// Contrato de lectura/escritura del overlay de estado en vivo (retrasos y bloqueos).
/// La escritura es necesaria para que el pipeline de telemetría propague el estado
/// a las réplicas de planificación cuando la infraestructura corre con >1 instancia.
/// </summary>
public interface ILiveScheduleOverlay
{
    void SetDelay(string tripId, int stopSequence, int delaySeconds);
    void SetSegmentBlockedOrDeviated(string tripId, string stopId, bool isBlocked);

    int GetDelaySeconds(string tripId, int stopSequence);
    bool IsSegmentBlockedOrDeviated(string tripId, string stopId);
}

public sealed class EmptyLiveScheduleOverlay : ILiveScheduleOverlay
{
    public static readonly EmptyLiveScheduleOverlay Instance = new();
    public void SetDelay(string tripId, int stopSequence, int delaySeconds) { }
    public void SetSegmentBlockedOrDeviated(string tripId, string stopId, bool isBlocked) { }
    public int GetDelaySeconds(string tripId, int stopSequence) => 0;
    public bool IsSegmentBlockedOrDeviated(string tripId, string stopId) => false;
}
