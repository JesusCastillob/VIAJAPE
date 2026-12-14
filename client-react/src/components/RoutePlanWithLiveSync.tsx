import { useCallback, useEffect, useMemo, useState } from "react";
import * as signalR from "@microsoft/signalr";
import type {
  JourneyOption,
  RoutePlanRequest,
  RoutePlanResponse,
  StopEtaUpdate,
  StopWalkCandidate,
  VehiclePositionUpdate,
} from "../types/transitRouting";
import {
  formatCategoryLabel,
  formatCurrency,
  formatDurationMinutes,
  formatSecondsToClock,
} from "../utils/transitFormatters";

interface RoutePlanWithLiveSyncProps {
  apiBaseUrl?: string;
  originWalks: StopWalkCandidate[];
  destinationWalks: StopWalkCandidate[];
  departureTimeSeconds: number;
  maxTransfers?: number;
}

export function RoutePlanWithLiveSync({
  apiBaseUrl = "",
  originWalks,
  destinationWalks,
  departureTimeSeconds,
  maxTransfers = 2,
}: RoutePlanWithLiveSyncProps) {
  const [options, setOptions] = useState<JourneyOption[]>([]);
  const [selectedIndex, setSelectedIndex] = useState<number>(0);
  const [loading, setLoading] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);

  const [hubStatus, setHubStatus] = useState<"DISCONNECTED" | "CONNECTING" | "CONNECTED">("DISCONNECTED");
  const [etaByStop, setEtaByStop] = useState<Record<string, StopEtaUpdate>>({});
  const [busByRoute, setBusByRoute] = useState<Record<string, VehiclePositionUpdate>>({});

  const planRoute = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);

      const payload: RoutePlanRequest = {
        originWalks,
        destinationWalks,
        departureTimeSeconds,
        maxTransfers: Math.min(Math.max(maxTransfers, 0), 2),
      };

      try {
        const response = await fetch(`${apiBaseUrl}/api/v1/routes/plan`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          signal,
          body: JSON.stringify(payload),
        });

        if (!response.ok) {
          throw new Error(`Error al planificar ruta (HTTP ${response.status})`);
        }

        const data: RoutePlanResponse = await response.json();
        setOptions(data.options ?? []);
        setSelectedIndex(0);
        setEtaByStop({});
        setBusByRoute({});
      } catch (err) {
        if ((err as Error).name !== "AbortError") {
          setError((err as Error).message || "No se pudieron obtener rutas.");
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [apiBaseUrl, originWalks, destinationWalks, departureTimeSeconds, maxTransfers]
  );

  useEffect(() => {
    const controller = new AbortController();
    planRoute(controller.signal);
    return () => controller.abort();
  }, [planRoute]);

  const selectedOption = options[selectedIndex] ?? null;

  const activeSubscriptions = useMemo(() => {
    if (!selectedOption) {
      return { routeIds: [] as string[], stopIds: [] as string[] };
    }

    const routeSet = new Set<string>();
    const stopSet = new Set<string>();

    for (const leg of selectedOption.legs) {
      if (leg.mode === "TRANSIT") {
        if (leg.routeId) routeSet.add(leg.routeId);
        if (leg.fromStopId) stopSet.add(leg.fromStopId);
      }
    }

    return {
      routeIds: Array.from(routeSet),
      stopIds: Array.from(stopSet),
    };
  }, [selectedOption]);

  useEffect(() => {
    if (activeSubscriptions.routeIds.length === 0 && activeSubscriptions.stopIds.length === 0) {
      return;
    }

    let isCancelled = false;
    const hubUrl = `${apiBaseUrl}/hubs/transit-live`;

    const connection = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl)
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .build();

    const subscribeAll = async () => {
      for (const routeId of activeSubscriptions.routeIds) {
        await connection.invoke("SubscribeToRoute", routeId);
      }
      for (const stopId of activeSubscriptions.stopIds) {
        await connection.invoke("SubscribeToStop", stopId);
      }
    };

    connection.on("ReceiveStopEta", (update: StopEtaUpdate) => {
      if (isCancelled) return;
      setEtaByStop((prev) => ({
        ...prev,
        [update.stopId]: update,
      }));
    });

    connection.on("ReceiveVehiclePosition", (position: VehiclePositionUpdate) => {
      if (isCancelled) return;
      setBusByRoute((prev) => {
        const matchedLeg = selectedOption?.legs.find(
          (l) => l.mode === "TRANSIT" && l.tripId === position.tripId && l.routeId
        );
        const routeKey = matchedLeg?.routeId ?? position.tripId;
        return {
          ...prev,
          [routeKey]: position,
        };
      });
    });

    connection.onreconnecting(() => {
      if (!isCancelled) setHubStatus("CONNECTING");
    });

    connection.onreconnected(async () => {
      if (isCancelled) return;
      setHubStatus("CONNECTED");
      await subscribeAll();
    });

    connection.onclose(() => {
      if (!isCancelled) setHubStatus("DISCONNECTED");
    });

    setHubStatus("CONNECTING");
    connection
      .start()
      .then(async () => {
        if (isCancelled) return;
        setHubStatus("CONNECTED");
        await subscribeAll();
      })
      .catch((err) => {
        if (!isCancelled) {
          console.error("Error conectando a SignalR:", err);
          setHubStatus("DISCONNECTED");
        }
      });

    return () => {
      isCancelled = true;
      connection.stop().catch(() => {});
    };
  }, [apiBaseUrl, activeSubscriptions, selectedOption]);

  return (
    <section aria-label="Planificador de rutas con tarifas y telemetría en vivo">
      <header style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: 12 }}>
        <div>
          <h2>Opciones de Ruta (hasta {maxTransfers} transbordos)</h2>
          <p>
            Salida programada: <strong>{formatSecondsToClock(departureTimeSeconds)}</strong> · SignalR:{" "}
            <strong>{hubStatus}</strong>
          </p>
        </div>
        <button type="button" onClick={() => planRoute()} disabled={loading}>
          {loading ? "Calculando..." : "Recalcular"}
        </button>
      </header>

      {error && (
        <div role="alert" style={{ padding: 12, border: "1px solid #d93025", marginTop: 12 }}>
          {error}
        </div>
      )}

      {!loading && options.length === 0 && !error && (
        <p>No se encontraron combinaciones válidas para el origen y destino seleccionados.</p>
      )}

      {options.length > 0 && (
        <div style={{ display: "flex", flexWrap: "wrap", gap: 8, marginTop: 12 }}>
          {options.map((opt, idx) => {
            const isSelected = idx === selectedIndex;
            return (
              <button
                key={`${opt.category}-${idx}`}
                type="button"
                onClick={() => setSelectedIndex(idx)}
                aria-pressed={isSelected}
                style={{
                  padding: "10px 14px",
                  borderRadius: 8,
                  border: isSelected ? "2px solid #0066cc" : "1px solid #cbd5e1",
                  fontWeight: isSelected ? 700 : 500,
                  cursor: "pointer",
                  textAlign: "left",
                }}
              >
                <div>{formatCategoryLabel(opt.category)}</div>
                <div>
                  {formatDurationMinutes(opt.totalDurationSeconds)} ·{" "}
                  {opt.transferCount === 0
                    ? "Directo"
                    : `${opt.transferCount} ${opt.transferCount === 1 ? "transbordo" : "transbordos"}`}{" "}
                  · <strong>{formatCurrency(opt.totalFare, opt.currency)}</strong>
                </div>
              </button>
            );
          })}
        </div>
      )}

      {selectedOption && (
        <div style={{ marginTop: 16 }}>
          <div style={{ marginBottom: 12 }}>
            <strong>Total estimado:</strong> {formatCurrency(selectedOption.totalFare, selectedOption.currency)} ·{" "}
            <strong>Duración:</strong> {formatDurationMinutes(selectedOption.totalDurationSeconds)} ·{" "}
            <strong>Transbordos:</strong> {selectedOption.transferCount}
          </div>

          <ol style={{ display: "grid", gap: 10, paddingLeft: 20 }}>
            {selectedOption.legs.map((leg, index) => {
              const liveEta = leg.mode === "TRANSIT" ? etaByStop[leg.fromStopId] : undefined;
              const liveBus =
                leg.mode === "TRANSIT" && leg.routeId ? busByRoute[leg.routeId] : undefined;

              return (
                <li
                  key={`${leg.mode}-${leg.routeId ?? "walk"}-${leg.fromStopId}-${index}`}
                  style={{
                    padding: 12,
                    borderRadius: 8,
                    border: "1px solid #e2e8f0",
                  }}
                >
                  <div>
                    <strong>
                      {leg.mode === "WALK"
                        ? "Caminata / Transbordo peatonal"
                        : `Transporte · Ruta ${leg.routeId}`}
                    </strong>{" "}
                    ({formatSecondsToClock(leg.departureSeconds)} → {formatSecondsToClock(leg.arrivalSeconds)})
                  </div>

                  <div>
                    De <code>{leg.fromStopId}</code> a <code>{leg.toStopId}</code>
                    {leg.mode === "TRANSIT" && (
                      <>
                        {" "}
                        · Pasaje tramo:{" "}
                        <strong>{formatCurrency(leg.fareAmount, selectedOption.currency)}</strong>
                      </>
                    )}
                  </div>

                  {leg.mode === "TRANSIT" && (
                    <div style={{ marginTop: 6, fontSize: "0.92rem" }}>
                      {liveEta ? (
                        liveEta.isDeviated ? (
                          <span>
                            <strong>Alerta en vivo:</strong> Unidad {liveEta.vehicleId} fuera de ruta oficial.
                          </span>
                        ) : (
                          <span>
                            <strong>ETA en vivo ({liveEta.vehicleId}):</strong>{" "}
                            {liveEta.etaSeconds !== null
                              ? `${Math.max(0, Math.ceil(liveEta.etaSeconds / 60))} min (${liveEta.etaSeconds} s)`
                              : "Sin dato"}{" "}
                            · Confianza: {liveEta.confidence}
                          </span>
                        )
                      ) : (
                        <span>Esperando actualización SignalR para paradero {leg.fromStopId}...</span>
                      )}

                      {liveBus && (
                        <div>
                          GPS vivo ({liveBus.vehicleId}): ({liveBus.latitude.toFixed(4)},{" "}
                          {liveBus.longitude.toFixed(4)})
                          {typeof liveBus.delaySeconds === "number" && liveBus.delaySeconds > 0
                            ? ` · Retraso reportado: +${liveBus.delaySeconds} s`
                            : ""}
                        </div>
                      )}
                    </div>
                  )}
                </li>
              );
            })}
          </ol>
        </div>
      )}
    </section>
  );
}
