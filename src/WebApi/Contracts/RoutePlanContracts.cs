using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using TransitRouting.Domain.Routing;

namespace TransitRouting.WebApi.Contracts;

/// <summary>
/// Contrato de entrada para POST /api/v1/routes/plan con validación de invariantes.
/// </summary>
public sealed record StopWalkDto(
    [property: JsonRequired] string StopId,
    [property: Range(0, 7200)] int WalkSeconds);

public sealed record RoutePlanRequest(
    [property: JsonRequired, MinLength(1), MaxLength(50)] IReadOnlyList<StopWalkDto> OriginWalks,
    [property: JsonRequired, MinLength(1), MaxLength(50)] IReadOnlyList<StopWalkDto> DestinationWalks,
    [property: Range(0, 86399)] int DepartureTimeSeconds,
    [property: Range(0, 5)] int? MaxTransfers = 2,
    string? Currency = "PEN");

/// <summary>
/// Resultado de planificación con metadatos del snapshot y estado del overlay en vivo.
/// </summary>
public sealed record RoutePlanResponse(
    DateTimeOffset GraphLoadedAt,
    bool LiveOverlayActive,
    string Currency,
    IReadOnlyList<JourneyOption> Options);
