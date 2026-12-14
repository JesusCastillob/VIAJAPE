using StackExchange.Redis;
using TransitRouting.Application.Routing;
using TransitRouting.Application.UseCases.Telemetry;
using TransitRouting.Domain.Interfaces;
using TransitRouting.Domain.Routing;
using TransitRouting.Domain.Services;
using TransitRouting.Infrastructure.Caching;
using TransitRouting.Infrastructure.Persistence;
using TransitRouting.Infrastructure.Routing;
using TransitRouting.Infrastructure.Simulation;
using TransitRouting.WebApi.Hubs;
using TransitRouting.WebApi.Realtime;

var builder = WebApplication.CreateBuilder(args);

string pgConn = builder.Configuration.GetConnectionString("TransitDb") ?? string.Empty;
string redisConn = builder.Configuration.GetConnectionString("Redis") ?? string.Empty;

if (!string.IsNullOrWhiteSpace(redisConn))
{
    builder.Services.AddSingleton<IConnectionMultiplexer>(
        _ => ConnectionMultiplexer.Connect(redisConn));
    builder.Services.AddSingleton<IDeviationStateStore, RedisDeviationStateStore>();
}

if (!string.IsNullOrWhiteSpace(pgConn))
{
    builder.Services.AddScoped<ITransitTelemetryRepository>(_ => new PostGisTelemetryRepository(pgConn));
    builder.Services.AddSingleton<IRaptorGraphProvider>(_ => new PostgresRaptorGraphProvider(pgConn));
    builder.Services.AddHostedService<RaptorGraphWarmupService>();
}

builder.Services.AddSingleton<InMemoryLiveScheduleOverlay>();
builder.Services.AddSingleton<ILiveScheduleOverlay>(sp => sp.GetRequiredService<InMemoryLiveScheduleOverlay>());
builder.Services.AddSingleton<EtaCalculationService>();
builder.Services.AddSingleton<ILiveEtaPublisher, SignalREtaPublisher>();
builder.Services.AddScoped<EvaluateTelemetryUseCase>();

var signalRBuilder = builder.Services.AddSignalR();
if (!string.IsNullOrWhiteSpace(redisConn))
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

app.MapGet("/health", () => Results.Ok(new { status = "healthy", utc = DateTimeOffset.UtcNow }));
app.MapHub<TransitLiveHub>("/hubs/transit-live");

app.MapPost("/api/v1/telemetry/evaluate", async (
    EvaluateTelemetryCommand command,
    EvaluateTelemetryUseCase useCase,
    CancellationToken ct) =>
{
    var result = await useCase.ExecuteAsync(command, ct);
    return Results.Ok(result);
});

app.MapPost("/api/v1/routes/plan", (
    RoutePlanRequest request,
    IRaptorGraphProvider graphProvider,
    ILiveScheduleOverlay liveOverlay) =>
{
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

    return Results.Ok(new
    {
        graphLoadedAt = snapshot.LoadedAt,
        currency = request.Currency ?? "PEN",
        options
    });
});

app.Run();

public sealed record StopWalkDto(string StopId, int WalkSeconds);

public sealed record RoutePlanRequest(
    IReadOnlyList<StopWalkDto> OriginWalks,
    IReadOnlyList<StopWalkDto> DestinationWalks,
    int DepartureTimeSeconds,
    int? MaxTransfers = 2,
    string? Currency = "PEN"
);

public partial class Program { }
