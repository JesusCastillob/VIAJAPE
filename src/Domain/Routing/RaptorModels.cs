namespace TransitRouting.Domain.Routing;

public sealed record StopNode(string StopId, string Name, double Lat, double Lon);
public sealed record RouteTripSchedule(string RouteId, string TripId, IReadOnlyList<StopArrival> Stops);
public sealed record StopArrival(string StopId, int StopSequence, int ArrivalSeconds, int DepartureSeconds);
public sealed record FootpathTransfer(string FromStopId, string ToStopId, int WalkSeconds);
