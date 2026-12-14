export type LegMode = "WALK" | "TRANSIT";
export type JourneyCategory = "FASTEST" | "CHEAPEST" | "FEWEST_TRANSFERS" | "CANDIDATE";
export type EtaConfidence = "HIGH" | "MEDIUM" | "LOW";

export interface JourneyLeg {
  mode: LegMode;
  routeId: string | null;
  tripId: string | null;
  fromStopId: string;
  toStopId: string;
  departureSeconds: number;
  arrivalSeconds: number;
  fareAmount: number;
}

export interface JourneyOption {
  category: JourneyCategory;
  totalDurationSeconds: number;
  transferCount: number;
  totalFare: number;
  currency: string;
  legs: JourneyLeg[];
}

export interface RoutePlanResponse {
  graphLoadedAt?: string;
  currency?: string;
  options: JourneyOption[];
}

export interface StopWalkCandidate {
  stopId: string;
  walkSeconds: number;
}

export interface RoutePlanRequest {
  originWalks: StopWalkCandidate[];
  destinationWalks: StopWalkCandidate[];
  departureTimeSeconds: number;
  maxTransfers: number;
}

export interface StopEtaUpdate {
  vehicleId: string;
  tripId: string;
  stopId: string;
  distanceToRouteMeters: number;
  isDeviated: boolean;
  etaSeconds: number | null;
  confidence: EtaConfidence;
}

export interface VehiclePositionUpdate {
  vehicleId: string;
  tripId: string;
  latitude: number;
  longitude: number;
  speedMetersPerSecond: number;
  isDeviated: boolean;
  delaySeconds?: number;
  recordedAt: string;
}
