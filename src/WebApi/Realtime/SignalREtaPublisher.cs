using Microsoft.AspNetCore.SignalR;
using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;
using TransitRouting.WebApi.Hubs;

namespace TransitRouting.WebApi.Realtime;

public sealed class SignalREtaPublisher(IHubContext<TransitLiveHub> hubContext) : ILiveEtaPublisher
{
    public async Task PublishStopEtaAsync(
        TelemetryEvaluationResult result,
        CancellationToken cancellationToken = default)
    {
        await hubContext.Clients
            .Group($"stop:{result.StopId}")
            .SendAsync("ReceiveStopEta", result, cancellationToken);
    }

    public async Task PublishVehiclePositionAsync(
        string routeId,
        GpsPing ping,
        bool isDeviated,
        int delaySeconds = 0,
        CancellationToken cancellationToken = default)
    {
        await hubContext.Clients
            .Group($"route:{routeId}")
            .SendAsync("ReceiveVehiclePosition", new
            {
                ping.VehicleId,
                ping.TripId,
                ping.Latitude,
                ping.Longitude,
                ping.SpeedMetersPerSecond,
                isDeviated,
                delaySeconds,
                ping.RecordedAt
            }, cancellationToken);
    }
}
