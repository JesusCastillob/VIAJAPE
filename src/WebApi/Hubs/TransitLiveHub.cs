using Microsoft.AspNetCore.SignalR;

namespace TransitRouting.WebApi.Hubs;

public sealed class TransitLiveHub : Hub
{
    public async Task SubscribeToStop(string stopId)
        => await Groups.AddToGroupAsync(Context.ConnectionId, $"stop:{stopId}");

    public async Task UnsubscribeFromStop(string stopId)
        => await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"stop:{stopId}");

    public async Task SubscribeToRoute(string routeId)
        => await Groups.AddToGroupAsync(Context.ConnectionId, $"route:{routeId}");
}
