using StackExchange.Redis;
using TransitRouting.Application.Abstractions;
using TransitRouting.Application.Routing;
using TransitRouting.Application.UseCases.Telemetry;
using TransitRouting.Domain.Interfaces;
using TransitRouting.Domain.Routing;
using TransitRouting.Domain.Services;
using TransitRouting.Infrastructure.Caching;
using TransitRouting.Infrastructure.Persistence;
using TransitRouting.Infrastructure.Routing;
using TransitRouting.Infrastructure.Security;
using TransitRouting.Infrastructure.Simulation;
using TransitRouting.WebApi.Configuration;
using TransitRouting.WebApi.Contracts;
using TransitRouting.WebApi.Hubs;
using TransitRouting.WebApi.Middleware;
using TransitRouting.WebApi.Realtime;

var builder = WebApplication.CreateBuilder(args);

// Fail-fast en Producción: credenciales por defecto, conexiones o claves de ingestión faltantes.
StartupValidator.ValidateOrThrow(builder);

string pgConn = builder.Configuration.GetConnectionString("TransitDb") ?? string.Empty;
string redisConn = builder.Configuration.GetConnectionString("Redis") ?? string.Empty;

IConnectionMultiplexer? redisMultiplexer = null;
if (!string.IsNullOrWhiteSpace(redisConn))
{
    redisMultiplexer = ConnectionMultiplexer.Connect(redisConn);
    builder.Services.AddSingleton(redisMultiplexer);
    builder.Services.AddSingleton<IDeviationStateStore, RedisDeviationStateStore>();
}
else
{
    builder.Services.AddSingleton<IDeviationStateStore, InMemoryDeviationStateStore>();
}

if (!string.IsNullOrWhiteSpace(pgConn))
{
    builder.Services.AddScoped<ITransitTelemetryRepository>(_ => new PostGisTelemetryRepository(pgConn));
    builder.Services.AddSingleton<IRaptorGraphProvider>(_ => new PostgresRaptorGraphProvider(pgConn));
    builder.Services.AddHostedService<RaptorGraphWarmupService>();
}
else if (builder.Configuration.GetValue<bool>("Demo:UseInMemorySeed"))
{
    // Modo demo/desarrollo sin PostGIS: red seed en memoria para poder mostrar la app.
    builder.Services.AddSingleton<InMemoryTelemetryRepository>(sp =>
    {
        var repo = new InMemoryTelemetryRepository();
        repo.SeedHistoricalSpeed(7.5);

        // Geometría aproximada del Corredor Rojo (Lima) de Avenida a Naranjal.
        var shape = new List<(double Lat, double Lon)>
        {
            (-12.0464, -77.0436), (-12.0601, -77.0389), (-12.0738, -77.0328),
            (-12.0872, -77.0269), (-12.0998, -77.0211), (-12.1129, -77.0148)
        };
        string[] stopIds = ["STOP_CR_AVENIDA", "STOP_CR_TOMASALBA", "STOP_CR_CENTRO",
                           "STOP_CR_MARSANO", "STOP_CR_ANGAMOS", "STOP_CR_NARANJAL"];
        var stops = shape.Select((pt, i) => new InMemoryTelemetryRepository.StopPoint(stopIds[i], i + 1, pt.Lat, pt.Lon)).ToList();

        for (int i = 0; i < 8; i++)
        {
            repo.RegisterTrip(new($"TRIP_CR_{i:D2}", "ROUTE_CORREDOR_ROJO", stops, shape));
            repo.RegisterTrip(new($"TRIP_MV_{i:D2}", "ROUTE_METRO_VERDE", stops, shape));
        }
        return repo;
    });
    builder.Services.AddSingleton<ITransitTelemetryRepository>(sp => sp.GetRequiredService<InMemoryTelemetryRepository>());
    builder.Services.AddSingleton<IRaptorGraphProvider>(sp =>
    {
        var provider = new InMemoryRaptorGraphProvider();
        provider.ReloadAsync().GetAwaiter().GetResult();
        return provider;
    });
}

// Overlay en vivo: compartido vía Redis cuando está disponible (consistencia entre réplicas),
// con fallback a caché local para degradación elegante on-premise sin Redis.
builder.Services.AddSingleton<InMemoryLiveScheduleOverlay>();
if (redisMultiplexer is not null)
{
    builder.Services.AddSingleton(sp =>
    {
        var shared = new RedisLiveScheduleOverlay(
            sp.GetRequiredService<IConnectionMultiplexer>(),
            cacheTtl: TimeSpan.FromSeconds(5));
        return (ILiveScheduleOverlay)new DistributedLiveScheduleOverlay(
            shared,
            sp.GetRequiredService<InMemoryLiveScheduleOverlay>(),
            sp.GetRequiredService<ILogger<DistributedLiveScheduleOverlay>>());
    });
}
else
{
    builder.Services.AddSingleton<ILiveScheduleOverlay>(sp => sp.GetRequiredService<InMemoryLiveScheduleOverlay>());
}

builder.Services.AddSingleton<EtaCalculationService>();
builder.Services.AddSingleton<ILiveEtaPublisher, SignalREtaPublisher>();
builder.Services.AddSingleton<ITelemetryPipelineOptions>(sp => new ConfigurationTelemetryOptions(sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<ITelemetryRateLimiter, SlidingWindowRateLimiter>();
builder.Services.AddSingleton<IIngestKeyValidator>(sp =>
{
    var keys = sp.GetRequiredService<IConfiguration>().GetSection("Security:IngestApiKeys").Get<string[]>() ?? [];
    return new ConfigurationIngestKeyValidator(keys);
});
builder.Services.AddScoped<EvaluateTelemetryUseCase>();

var signalRBuilder = builder.Services.AddSignalR();
if (redisMultiplexer is not null)
{
    signalRBuilder.AddStackExchangeRedis(redisConn, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("TransitLiveBackplane:");
    });
}

if (builder.Configuration.GetValue<bool>("TelemetrySimulator:Enabled"))
{
    builder.Services.AddHostedService<TransitTelemetrySimulatorService>();
}

var app = builder.Build();

app.UseMiddleware<GlobalErrorHandlingMiddleware>();

app.MapGet("/health", (IRaptorGraphProvider? graphProvider) =>
{
    object? graph = graphProvider?.Current is { } snapshot
        ? new { loadedAt = snapshot.LoadedAt, routes = snapshot.SchedulesByRoute.Count }
        : null;
    return Results.Ok(new { status = "healthy", utc = DateTimeOffset.UtcNow, graph });
});

app.MapHub<TransitLiveHub>("/hubs/transit-live");

app.MapPost("/api/v1/telemetry/evaluate", async (
    HttpContext httpContext,
    EvaluateTelemetryCommand command,
    EvaluateTelemetryUseCase useCase,
    IIngestKeyValidator keyValidator,
    ITelemetryRateLimiter rateLimiter,
    CancellationToken ct) =>
{
    // Autenticación de servicio: los pings GPS solo son aceptados de ingestores registrados.
    string? apiKey = httpContext.Request.Headers["X-Api-Key"];
    if (!keyValidator.IsValid(apiKey))
    {
        return Results.Json(
            new { error = "unauthorized", detail = "X-Api-Key ausente o inválida." },
            statusCode: StatusCodes.Status401Unauthorized);
    }

    // Anti-abuso por vehículo: evita inundaciones de telemetría falsa desde un mismo emisor.
    int maxPerMinute = httpContext.RequestServices
        .GetRequiredService<IConfiguration>().GetValue("Security:TelemetryMaxRequestsPerMinute", 60);
    if (!rateLimiter.TryConsume(command.VehicleId, maxPerMinute, TimeSpan.FromMinutes(1)))
    {
        return Results.Json(
            new { error = "rate_limited", detail = $"Límite de {maxPerMinute} req/min excedido para el vehículo." },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    var result = await useCase.ExecuteAsync(command, ct);
    return Results.Ok(result);
});

app.MapPost("/api/v1/routes/plan", (
    RoutePlanRequest request,
    IRaptorGraphProvider graphProvider,
    ILiveScheduleOverlay liveOverlay) =>
{
    if (request.OriginWalks.Any(w => string.IsNullOrWhiteSpace(w.StopId)) ||
        request.DestinationWalks.Any(w => string.IsNullOrWhiteSpace(w.StopId)))
    {
        return Results.BadRequest(new { error = "bad_request", detail = "StopId no puede ser vacío." });
    }

    var snapshot = graphProvider.Current;
    var router = snapshot.CreateMultiCriteriaRouter(liveOverlay);

    var originWalks = request.OriginWalks.Select(w => (w.StopId, w.WalkSeconds)).ToList();
    var destWalks = request.DestinationWalks.Select(w => (w.StopId, w.WalkSeconds)).ToList();

    var options = router.FindJourneyOptions(
        originWalks,
        destWalks,
        request.DepartureTimeSeconds,
        request.MaxTransfers ?? 2,
        request.Currency ?? "PEN");

    return Results.Ok(new RoutePlanResponse(
        GraphLoadedAt: snapshot.LoadedAt,
        LiveOverlayActive: true,
        Currency: request.Currency ?? "PEN",
        Options: options));
}).DisableAntiforgery();

app.Run();

public partial class Program { }
