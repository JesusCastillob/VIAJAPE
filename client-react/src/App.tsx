import { RoutePlanWithLiveSync } from "./components/RoutePlanWithLiveSync";

export function App() {
  return (
    <main style={{ maxWidth: 760, margin: "24px auto", padding: "0 16px", fontFamily: "system-ui, sans-serif" }}>
      <RoutePlanWithLiveSync
        apiBaseUrl=""
        originWalks={[
          { stopId: "P_INICIO", walkSeconds: 180 },
          { stopId: "P_AV_DIRECTA", walkSeconds: 300 },
        ]}
        destinationWalks={[{ stopId: "P_DESTINO", walkSeconds: 120 }]}
        departureTimeSeconds={8 * 3600}
        maxTransfers={2}
      />
    </main>
  );
}
