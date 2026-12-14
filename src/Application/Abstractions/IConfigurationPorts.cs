namespace TransitRouting.Application.Abstractions;

/// <summary>
/// Puerto de configuración del pipeline de telemetría.
/// Definido en la capa de Aplicación para evitar dependencias inversas hacia WebApi.
/// </summary>
public interface ITelemetryPipelineOptions
{
    /// <summary>Umbral (metros) para considerar un ping como outlier de desvío.</summary>
    double DeviationThresholdMeters { get; }

    /// <summary>Observaciones consecutivas fuera de ruta necesarias para declarar desvío activo.</summary>
    int ConsecutiveOutliersRequired { get; }
}
