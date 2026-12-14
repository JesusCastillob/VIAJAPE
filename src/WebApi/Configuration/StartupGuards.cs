using TransitRouting.Application.Abstractions;

namespace TransitRouting.WebApi.Configuration;

/// <summary>
/// Adaptador de ITelemetryPipelineOptions sobre IConfiguration.
/// Fail-fast: valida rangos en la construcción para evitar configuraciones inválidas en runtime.
/// </summary>
public sealed class ConfigurationTelemetryOptions(IConfiguration configuration) : ITelemetryPipelineOptions
{
    public double DeviationThresholdMeters { get; } = ReadThreshold(configuration);
    public int ConsecutiveOutliersRequired { get; } = ReadConsecutive(configuration);

    private static double ReadThreshold(IConfiguration cfg)
    {
        double value = cfg.GetValue("TelemetryPipeline:DeviationThresholdMeters", 120.0);
        if (value is <= 0 or > 5000)
            throw new InvalidOperationException(
                $"TelemetryPipeline:DeviationThresholdMeters fuera de rango (0,5000]: {value}");
        return value;
    }

    private static int ReadConsecutive(IConfiguration cfg)
    {
        int value = cfg.GetValue("TelemetryPipeline:ConsecutiveOutliersRequired", 3);
        if (value is < 1 or > 20)
            throw new InvalidOperationException(
                $"TelemetryPipeline:ConsecutiveOutliersRequired fuera de rango [1,20]: {value}");
        return value;
    }
}

/// <summary>
/// Validación fail-fast del entorno de despliegue: exige credenciales explícitas
/// y conexiones configuradas cuando el host corre en Producción.
/// </summary>
public static class StartupValidator
{
    private static readonly string[] KnownWeakSecrets =
    [
        "CambiarEstaClaveSegura_2026!",
        "cambiar-esta-clave",
        "changeme",
        "password123"
    ];

    public static void ValidateOrThrow(WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsProduction())
            return;

        var errors = new List<string>();

        string pgConn = builder.Configuration.GetConnectionString("TransitDb") ?? string.Empty;
        string redisConn = builder.Configuration.GetConnectionString("Redis") ?? string.Empty;

        if (string.IsNullOrWhiteSpace(pgConn))
            errors.Add("Falta ConnectionStrings:TransitDb en Producción.");

        if (string.IsNullOrWhiteSpace(redisConn))
            errors.Add("Falta ConnectionStrings:Redis en Producción (requerido para backplane SignalR y overlay compartido).");

        foreach (var (key, value) in builder.Configuration.AsEnumerable())
        {
            if (string.IsNullOrEmpty(value)) continue;
            if (KnownWeakSecrets.Any(weak => value.Contains(weak, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"La configuración '{key}' contiene un secreto por defecto. Defina credenciales propias vía variables de entorno/.env.");
            }
        }

        var ingestKeys = builder.Configuration.GetSection("Security:IngestApiKeys").Get<string[]>() ?? [];
        if (ingestKeys.Length == 0)
        {
            errors.Add("Falta Security:IngestApiKeys en Producción: el endpoint de telemetría quedaría sin autenticación.");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Validación de arranque fallida:\n - " + string.Join("\n - ", errors));
        }
    }
}
