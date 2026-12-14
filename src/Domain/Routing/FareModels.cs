namespace TransitRouting.Domain.Routing;

public sealed record FareRule(
    string RouteId,
    decimal BaseFare,
    string Currency = "PEN",
    string? IntegrationGroupId = null,
    decimal IntegratedTransferDiscount = 0m,
    int MaxTransferWindowSeconds = 5400
);

public interface IFarePolicy
{
    decimal CalculateLegFare(
        string routeId,
        int boardingSeconds,
        IReadOnlyList<JourneyLeg> previousTransitLegs);
}

public sealed class StandardTransitFarePolicy(
    IReadOnlyDictionary<string, FareRule> rulesByRoute,
    decimal defaultFallbackFare = 2.50m) : IFarePolicy
{
    public decimal CalculateLegFare(
        string routeId,
        int boardingSeconds,
        IReadOnlyList<JourneyLeg> previousTransitLegs)
    {
        if (!rulesByRoute.TryGetValue(routeId, out var rule))
            return defaultFallbackFare;

        if (previousTransitLegs.Count == 0)
            return rule.BaseFare;

        var firstLeg = previousTransitLegs[0];
        var lastLeg = previousTransitLegs[^1];

        if (!string.IsNullOrWhiteSpace(rule.IntegrationGroupId) &&
            rulesByRoute.TryGetValue(lastLeg.RouteId!, out var prevRule) &&
            prevRule.IntegrationGroupId == rule.IntegrationGroupId &&
            (boardingSeconds - firstLeg.DepartureSeconds) <= rule.MaxTransferWindowSeconds)
        {
            return Math.Max(0m, rule.BaseFare - rule.IntegratedTransferDiscount);
        }

        return rule.BaseFare;
    }
}

public sealed record JourneyLeg(
    string Mode,
    string? RouteId,
    string? TripId,
    string FromStopId,
    string ToStopId,
    int DepartureSeconds,
    int ArrivalSeconds,
    decimal FareAmount = 0m
);

public sealed record JourneyOption(
    string Category,
    int TotalDurationSeconds,
    int TransferCount,
    decimal TotalFare,
    string Currency,
    IReadOnlyList<JourneyLeg> Legs
);
