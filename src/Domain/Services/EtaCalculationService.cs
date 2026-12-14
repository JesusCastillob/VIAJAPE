using TransitRouting.Domain.Entities;

namespace TransitRouting.Domain.Services;

public sealed class EtaCalculationService(double avgDwellPerStopSeconds = 20.0)
{
    public (int? EtaSeconds, string Confidence) Calculate(
        GpsPing ping,
        RouteMetricsSnapshot metrics,
        bool isDeviated)
    {
        if (isDeviated)
            return (null, "LOW");

        if (metrics.RemainingMeters <= 15.0)
            return (0, "HIGH");

        double histSpeed = metrics.HistoricalSpeedMetersPerSecond is > 0.5
            ? metrics.HistoricalSpeedMetersPerSecond.Value
            : 5.5;

        double effectiveSpeed;
        string confidence;

        if (ping.SpeedMetersPerSecond > 1.5)
        {
            effectiveSpeed = (0.65 * ping.SpeedMetersPerSecond) + (0.35 * histSpeed);
            confidence = "HIGH";
        }
        else
        {
            effectiveSpeed = Math.Max(2.0, 0.75 * histSpeed);
            confidence = "MEDIUM";
        }

        double travelTimeSeconds = metrics.RemainingMeters / effectiveSpeed;
        double dwellTimeSeconds = metrics.StopsAhead * avgDwellPerStopSeconds;
        int etaSeconds = (int)Math.Round(travelTimeSeconds + dwellTimeSeconds);

        return (etaSeconds, confidence);
    }
}
