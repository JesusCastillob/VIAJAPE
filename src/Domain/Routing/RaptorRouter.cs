namespace TransitRouting.Domain.Routing;

public sealed class RaptorRouter(
    IReadOnlyDictionary<string, IReadOnlyList<RouteTripSchedule>> schedulesByRoute,
    IReadOnlyDictionary<string, IReadOnlyList<string>> routesByStop,
    IReadOnlyDictionary<string, IReadOnlyList<FootpathTransfer>> transfersByStop,
    ILiveScheduleOverlay? liveOverlay = null)
{
    private const int Infinity = int.MaxValue / 2;
    private readonly ILiveScheduleOverlay _live = liveOverlay ?? EmptyLiveScheduleOverlay.Instance;

    public IReadOnlyList<JourneyLeg> FindBestJourney(
        IReadOnlyList<(string StopId, int WalkSeconds)> originWalks,
        IReadOnlyList<(string StopId, int WalkSeconds)> destinationWalks,
        int departureTimeSeconds,
        int maxRounds = 3)
    {
        var bestArrival = new Dictionary<string, int>[maxRounds + 1];
        var earliestKnown = new Dictionary<string, int>();
        var parentLeg = new Dictionary<(int Round, string StopId), JourneyLeg>();
        var markedStops = new HashSet<string>();

        for (int r = 0; r <= maxRounds; r++)
            bestArrival[r] = new Dictionary<string, int>();

        foreach (var (stopId, walkSec) in originWalks)
        {
            int arr = departureTimeSeconds + walkSec;
            bestArrival[0][stopId] = arr;
            earliestKnown[stopId] = arr;
            markedStops.Add(stopId);
            parentLeg[(0, stopId)] = new JourneyLeg("WALK", null, null, "ORIGIN", stopId, departureTimeSeconds, arr);
        }

        for (int round = 1; round <= maxRounds; round++)
        {
            bestArrival[round] = new Dictionary<string, int>(bestArrival[round - 1]);
            var routesToScan = new Dictionary<string, string>();

            foreach (var stopId in markedStops)
            {
                if (!routesByStop.TryGetValue(stopId, out var routeIds)) continue;
                foreach (var routeId in routeIds)
                    routesToScan.TryAdd(routeId, stopId);
            }

            markedStops.Clear();

            foreach (var (routeId, _) in routesToScan)
            {
                if (!schedulesByRoute.TryGetValue(routeId, out var trips) || trips.Count == 0) continue;

                RouteTripSchedule? activeTrip = null;
                string? boardingStopId = null;
                int boardingTime = 0;

                var templateStops = trips[0].Stops;
                for (int i = 0; i < templateStops.Count; i++)
                {
                    string currentStopId = templateStops[i].StopId;

                    if (activeTrip is not null)
                    {
                        var st = activeTrip.Stops[i];
                        if (_live.IsSegmentBlockedOrDeviated(activeTrip.TripId, currentStopId))
                        {
                            activeTrip = null;
                        }
                        else
                        {
                            int liveArr = st.ArrivalSeconds + _live.GetDelaySeconds(activeTrip.TripId, st.StopSequence);
                            int prevBest = earliestKnown.GetValueOrDefault(currentStopId, Infinity);

                            if (liveArr < prevBest)
                            {
                                bestArrival[round][currentStopId] = liveArr;
                                earliestKnown[currentStopId] = liveArr;
                                markedStops.Add(currentStopId);
                                parentLeg[(round, currentStopId)] = new JourneyLeg(
                                    "TRANSIT", routeId, activeTrip.TripId,
                                    boardingStopId!, currentStopId,
                                    boardingTime, liveArr);
                            }
                        }
                    }

                    if (bestArrival[round - 1].TryGetValue(currentStopId, out int arrAtStop))
                    {
                        RouteTripSchedule? candidateTrip = null;
                        int candidateDep = Infinity;

                        foreach (var trip in trips)
                        {
                            var st = trip.Stops[i];
                            if (_live.IsSegmentBlockedOrDeviated(trip.TripId, currentStopId)) continue;
                            int liveDep = st.DepartureSeconds + _live.GetDelaySeconds(trip.TripId, st.StopSequence);
                            if (liveDep >= arrAtStop && liveDep < candidateDep)
                            {
                                candidateTrip = trip;
                                candidateDep = liveDep;
                            }
                        }

                        if (candidateTrip is not null && (activeTrip is null || candidateDep < boardingTime))
                        {
                            activeTrip = candidateTrip;
                            boardingStopId = currentStopId;
                            boardingTime = candidateDep;
                        }
                    }
                }
            }

            var newlyMarked = markedStops.ToList();
            foreach (var stopId in newlyMarked)
            {
                if (!transfersByStop.TryGetValue(stopId, out var transfers)) continue;
                int baseArr = bestArrival[round][stopId];

                foreach (var tr in transfers)
                {
                    int walkArr = baseArr + tr.WalkSeconds;
                    if (walkArr < earliestKnown.GetValueOrDefault(tr.ToStopId, Infinity))
                    {
                        bestArrival[round][tr.ToStopId] = walkArr;
                        earliestKnown[tr.ToStopId] = walkArr;
                        markedStops.Add(tr.ToStopId);
                        parentLeg[(round, tr.ToStopId)] = new JourneyLeg(
                            "WALK", null, null, stopId, tr.ToStopId, baseArr, walkArr);
                    }
                }
            }

            if (markedStops.Count == 0) break;
        }

        return ReconstructBestPath(destinationWalks, bestArrival, parentLeg, maxRounds);
    }

    private static IReadOnlyList<JourneyLeg> ReconstructBestPath(
        IReadOnlyList<(string StopId, int WalkSeconds)> destinationWalks,
        Dictionary<string, int>[] bestArrival,
        Dictionary<(int Round, string StopId), JourneyLeg> parentLeg,
        int maxRounds)
    {
        int bestTotalTime = Infinity;
        int bestRound = -1;
        string? bestDestStop = null;
        int finalWalkSec = 0;

        foreach (var (stopId, walkSec) in destinationWalks)
        {
            for (int r = 1; r <= maxRounds; r++)
            {
                if (bestArrival[r].TryGetValue(stopId, out int arr) && arr + walkSec < bestTotalTime)
                {
                    bestTotalTime = arr + walkSec;
                    bestRound = r;
                    bestDestStop = stopId;
                    finalWalkSec = walkSec;
                }
            }
        }

        if (bestDestStop is null) return [];

        var legs = new List<JourneyLeg>
        {
            new("WALK", null, null, bestDestStop, "DESTINATION", bestTotalTime - finalWalkSec, bestTotalTime)
        };

        string cursorStop = bestDestStop;
        int cursorRound = bestRound;

        while (cursorRound >= 0)
        {
            if (parentLeg.TryGetValue((cursorRound, cursorStop), out var leg))
            {
                legs.Add(leg);
                cursorStop = leg.FromStopId;
                if (leg.Mode == "TRANSIT") cursorRound--;
                if (cursorStop == "ORIGIN") break;
            }
            else if (cursorRound > 0)
            {
                cursorRound--;
            }
            else
            {
                break;
            }
        }

        legs.Reverse();
        return legs;
    }
}
