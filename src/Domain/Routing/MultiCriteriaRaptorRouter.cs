namespace TransitRouting.Domain.Routing;

public sealed class MultiCriteriaRaptorRouter(
    IReadOnlyDictionary<string, IReadOnlyList<RouteTripSchedule>> schedulesByRoute,
    IReadOnlyDictionary<string, IReadOnlyList<string>> routesByStop,
    IReadOnlyDictionary<string, IReadOnlyList<FootpathTransfer>> transfersByStop,
    IFarePolicy farePolicy,
    ILiveScheduleOverlay? liveOverlay = null)
{
    private readonly ILiveScheduleOverlay _live = liveOverlay ?? EmptyLiveScheduleOverlay.Instance;

    private sealed record ParetoLabel(
        int ArrivalSeconds,
        decimal AccumulatedFare,
        IReadOnlyList<JourneyLeg> Legs
    );

    public IReadOnlyList<JourneyOption> FindJourneyOptions(
        IReadOnlyList<(string StopId, int WalkSeconds)> originWalks,
        IReadOnlyList<(string StopId, int WalkSeconds)> destinationWalks,
        int departureTimeSeconds,
        int maxTransfers = 2,
        string currency = "PEN")
    {
        int maxRounds = Math.Clamp(maxTransfers, 0, 3) + 1;

        var roundLabels = new Dictionary<string, List<ParetoLabel>>[maxRounds + 1];
        var globalParetoByStop = new Dictionary<string, List<ParetoLabel>>();
        var markedStops = new HashSet<string>();

        for (int r = 0; r <= maxRounds; r++)
            roundLabels[r] = new Dictionary<string, List<ParetoLabel>>();

        foreach (var (stopId, walkSec) in originWalks)
        {
            int arr = departureTimeSeconds + walkSec;
            var initialLeg = new JourneyLeg("WALK", null, null, "ORIGIN", stopId, departureTimeSeconds, arr, 0m);
            var label = new ParetoLabel(arr, 0m, [initialLeg]);

            if (TryAddParetoLabel(globalParetoByStop, stopId, label))
            {
                AddRoundLabel(roundLabels[0], stopId, label);
                markedStops.Add(stopId);
            }
        }

        for (int round = 1; round <= maxRounds; round++)
        {
            var routesToScan = new HashSet<string>();
            foreach (var stopId in markedStops)
            {
                if (!routesByStop.TryGetValue(stopId, out var routeIds)) continue;
                foreach (var rId in routeIds) routesToScan.Add(rId);
            }

            markedStops.Clear();

            foreach (var routeId in routesToScan)
            {
                if (!schedulesByRoute.TryGetValue(routeId, out var trips) || trips.Count == 0)
                    continue;

                var activeBoardings = new List<(RouteTripSchedule Trip, string BoardingStopId, int BoardingTime, ParetoLabel BaseLabel, decimal LegFare)>();
                var templateStops = trips[0].Stops;

                for (int i = 0; i < templateStops.Count; i++)
                {
                    string currentStopId = templateStops[i].StopId;

                    for (int b = activeBoardings.Count - 1; b >= 0; b--)
                    {
                        var boarding = activeBoardings[b];
                        if (_live.IsSegmentBlockedOrDeviated(boarding.Trip.TripId, currentStopId))
                        {
                            activeBoardings.RemoveAt(b);
                            continue;
                        }

                        var stopInfo = boarding.Trip.Stops[i];
                        int liveArr = stopInfo.ArrivalSeconds + _live.GetDelaySeconds(boarding.Trip.TripId, stopInfo.StopSequence);
                        if (liveArr < boarding.BoardingTime) continue;

                        var newLeg = new JourneyLeg(
                            "TRANSIT",
                            routeId,
                            boarding.Trip.TripId,
                            boarding.BoardingStopId,
                            currentStopId,
                            boarding.BoardingTime,
                            liveArr,
                            boarding.LegFare);

                        var updatedLegs = new List<JourneyLeg>(boarding.BaseLabel.Legs) { newLeg };
                        var candidateLabel = new ParetoLabel(
                            liveArr,
                            boarding.BaseLabel.AccumulatedFare + boarding.LegFare,
                            updatedLegs);

                        if (TryAddParetoLabel(globalParetoByStop, currentStopId, candidateLabel))
                        {
                            AddRoundLabel(roundLabels[round], currentStopId, candidateLabel);
                            markedStops.Add(currentStopId);
                        }
                    }

                    if (roundLabels[round - 1].TryGetValue(currentStopId, out var prevLabels))
                    {
                        foreach (var prevLabel in prevLabels)
                        {
                            var candidateTrip = FindEarliestTrip(trips, i, prevLabel.ArrivalSeconds);
                            if (candidateTrip is null) continue;

                            var depStop = candidateTrip.Stops[i];
                            int liveDep = depStop.DepartureSeconds + _live.GetDelaySeconds(candidateTrip.TripId, depStop.StopSequence);

                            var priorTransitLegs = prevLabel.Legs.Where(l => l.Mode == "TRANSIT").ToList();
                            decimal legFare = farePolicy.CalculateLegFare(routeId, liveDep, priorTransitLegs);

                            activeBoardings.Add((candidateTrip, currentStopId, liveDep, prevLabel, legFare));
                        }
                    }
                }
            }

            var stopsToExpand = markedStops.ToList();
            foreach (var stopId in stopsToExpand)
            {
                if (!transfersByStop.TryGetValue(stopId, out var transfers)) continue;
                if (!roundLabels[round].TryGetValue(stopId, out var currentLabels)) continue;

                foreach (var label in currentLabels.ToList())
                {
                    if (label.Legs.Count > 0 && label.Legs[^1].Mode == "WALK") continue;

                    foreach (var tr in transfers)
                    {
                        int walkArr = label.ArrivalSeconds + tr.WalkSeconds;
                        var walkLeg = new JourneyLeg("WALK", null, null, stopId, tr.ToStopId, label.ArrivalSeconds, walkArr, 0m);
                        var walkLegs = new List<JourneyLeg>(label.Legs) { walkLeg };
                        var walkLabel = new ParetoLabel(walkArr, label.AccumulatedFare, walkLegs);

                        if (TryAddParetoLabel(globalParetoByStop, tr.ToStopId, walkLabel))
                        {
                            AddRoundLabel(roundLabels[round], tr.ToStopId, walkLabel);
                            markedStops.Add(tr.ToStopId);
                        }
                    }
                }
            }

            if (markedStops.Count == 0) break;
        }

        return BuildCategorizedResults(destinationWalks, roundLabels, departureTimeSeconds, maxRounds, currency);
    }

    private RouteTripSchedule? FindEarliestTrip(
        IReadOnlyList<RouteTripSchedule> trips,
        int stopIndex,
        int earliestReadySeconds)
    {
        foreach (var trip in trips)
        {
            var st = trip.Stops[stopIndex];
            if (_live.IsSegmentBlockedOrDeviated(trip.TripId, st.StopId)) continue;
            int liveDep = st.DepartureSeconds + _live.GetDelaySeconds(trip.TripId, st.StopSequence);
            if (liveDep >= earliestReadySeconds)
                return trip;
        }
        return null;
    }

    private static bool TryAddParetoLabel(
        Dictionary<string, List<ParetoLabel>> paretoByStop,
        string stopId,
        ParetoLabel candidate)
    {
        if (!paretoByStop.TryGetValue(stopId, out var existing))
        {
            paretoByStop[stopId] = [candidate];
            return true;
        }

        if (existing.Any(e => e.ArrivalSeconds <= candidate.ArrivalSeconds && e.AccumulatedFare <= candidate.AccumulatedFare))
            return false;

        existing.RemoveAll(e => candidate.ArrivalSeconds <= e.ArrivalSeconds && candidate.AccumulatedFare <= e.AccumulatedFare);
        existing.Add(candidate);
        return true;
    }

    private static void AddRoundLabel(
        Dictionary<string, List<ParetoLabel>> roundMap,
        string stopId,
        ParetoLabel label)
    {
        if (!roundMap.TryGetValue(stopId, out var list))
        {
            list = [];
            roundMap[stopId] = list;
        }
        list.Add(label);
    }

    private static IReadOnlyList<JourneyOption> BuildCategorizedResults(
        IReadOnlyList<(string StopId, int WalkSeconds)> destinationWalks,
        Dictionary<string, List<ParetoLabel>>[] roundLabels,
        int departureTimeSeconds,
        int maxRounds,
        string currency)
    {
        var allCompleted = new List<JourneyOption>();

        for (int round = 1; round <= maxRounds; round++)
        {
            foreach (var (destStopId, finalWalkSec) in destinationWalks)
            {
                if (!roundLabels[round].TryGetValue(destStopId, out var labels)) continue;

                foreach (var label in labels)
                {
                    int finalArrival = label.ArrivalSeconds + finalWalkSec;
                    var finalLeg = new JourneyLeg("WALK", null, null, destStopId, "DESTINATION", label.ArrivalSeconds, finalArrival, 0m);
                    var fullLegs = new List<JourneyLeg>(label.Legs) { finalLeg };

                    int transitCount = fullLegs.Count(l => l.Mode == "TRANSIT");
                    int transfers = Math.Max(0, transitCount - 1);

                    allCompleted.Add(new JourneyOption(
                        Category: "CANDIDATE",
                        TotalDurationSeconds: finalArrival - departureTimeSeconds,
                        TransferCount: transfers,
                        TotalFare: label.AccumulatedFare,
                        Currency: currency,
                        Legs: fullLegs));
                }
            }
        }

        if (allCompleted.Count == 0) return [];

        var results = new List<JourneyOption>();

        var fastest = allCompleted.OrderBy(o => o.TotalDurationSeconds).ThenBy(o => o.TotalFare).First();
        results.Add(fastest with { Category = "FASTEST" });

        var cheapest = allCompleted.OrderBy(o => o.TotalFare).ThenBy(o => o.TotalDurationSeconds).First();
        if (cheapest != fastest)
            results.Add(cheapest with { Category = "CHEAPEST" });

        var fewestTransfers = allCompleted.OrderBy(o => o.TransferCount).ThenBy(o => o.TotalDurationSeconds).First();
        if (fewestTransfers != fastest && fewestTransfers != cheapest)
            results.Add(fewestTransfers with { Category = "FEWEST_TRANSFERS" });

        return results;
    }
}
