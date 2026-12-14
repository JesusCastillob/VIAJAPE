namespace TransitRouting.Application.Abstractions;

/// <summary>
/// Puerto de verificación de identidades de servicio (ingestores de telemetría,
/// flotas de buses, operadores). Implementado en Infraestructura/WebApi.
/// </summary>
public interface IIngestKeyValidator
{
    /// <summary>Devuelve true si la API key provista está activa.</summary>
    bool IsValid(string? apiKey);
}

/// <summary>
/// Puerto anti-abuso para el endpoint de ingestión de telemetría.
/// </summary>
public interface ITelemetryRateLimiter
{
    /// <summary>Registra una observación y devuelve false si el cliente superó la ventana permitida.</summary>
    bool TryConsume(string clientId, int maxRequestsPerWindow, TimeSpan window);
}
