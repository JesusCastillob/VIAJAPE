import { useEffect, useRef, useState } from "react";
import * as signalR from "@microsoft/signalr";
import maplibregl from "maplibre-gl";
import "maplibre-gl/dist/maplibre-gl.css";

interface LiveVehicle {
  vehicleId: string;
  latitude: number;
  longitude: number;
  isDeviated: boolean;
}

interface StopEtaUpdate {
  vehicleId: string;
  stopId: string;
  etaSeconds: number | null;
  isDeviated: boolean;
  confidence: "HIGH" | "MEDIUM" | "LOW";
}

interface TransitMapProps {
  routeGeoJson: GeoJSON.FeatureCollection;
  activeRouteId: string;
  boardingStopId: string;
}

export function TransitLiveMap({
  routeGeoJson,
  activeRouteId,
  boardingStopId,
}: TransitMapProps) {
  const mapContainerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<maplibregl.Map | null>(null);
  const markersRef = useRef<Map<string, maplibregl.Marker>>(new Map());
  const [nextEta, setNextEta] = useState<StopEtaUpdate | null>(null);

  useEffect(() => {
    if (!mapContainerRef.current || mapRef.current) return;

    const map = new maplibregl.Map({
      container: mapContainerRef.current,
      style: "https://basemaps.cartocdn.com/gl/positron-gl-style/style.json",
      center: [-77.0428, -12.0464],
      zoom: 13,
    });

    map.on("load", () => {
      map.addSource("planned-route", {
        type: "geojson",
        data: routeGeoJson,
      });

      map.addLayer({
        id: "transit-legs",
        type: "line",
        source: "planned-route",
        filter: ["==", ["get", "mode"], "TRANSIT"],
        paint: {
          "line-color": "#0066CC",
          "line-width": 5,
        },
      });

      map.addLayer({
        id: "walk-legs",
        type: "line",
        source: "planned-route",
        filter: ["==", ["get", "mode"], "WALK"],
        paint: {
          "line-color": "#555555",
          "line-width": 4,
          "line-dasharray": [2, 2],
        },
      });
    });

    mapRef.current = map;
    return () => {
      map.remove();
      mapRef.current = null;
    };
  }, [routeGeoJson]);

  useEffect(() => {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/transit-live")
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .build();

    connection.on("ReceiveVehiclePosition", (bus: LiveVehicle) => {
      const map = mapRef.current;
      if (!map) return;

      let marker = markersRef.current.get(bus.vehicleId);
      if (!marker) {
        const el = document.createElement("div");
        el.style.width = "16px";
        el.style.height = "16px";
        el.style.borderRadius = "50%";
        el.style.border = "2px solid #FFFFFF";
        el.style.backgroundColor = bus.isDeviated ? "#D93025" : "#188038";

        marker = new maplibregl.Marker({ element: el })
          .setLngLat([bus.longitude, bus.latitude])
          .addTo(map);
        markersRef.current.set(bus.vehicleId, marker);
      } else {
        marker.setLngLat([bus.longitude, bus.latitude]);
        marker.getElement().style.backgroundColor = bus.isDeviated ? "#D93025" : "#188038";
      }
    });

    connection.on("ReceiveStopEta", (eta: StopEtaUpdate) => {
      if (eta.stopId === boardingStopId) {
        setNextEta(eta);
      }
    });

    connection.start().then(async () => {
      await connection.invoke("SubscribeToRoute", activeRouteId);
      await connection.invoke("SubscribeToStop", boardingStopId);
    });

    return () => {
      connection.stop();
    };
  }, [activeRouteId, boardingStopId]);

  return (
    <div style={{ display: "grid", gap: "12px" }}>
      <div
        ref={mapContainerRef}
        style={{ width: "100%", height: "420px", borderRadius: "8px", overflow: "hidden" }}
      />
      <div>
        {nextEta ? (
          nextEta.isDeviated ? (
            <strong>Alerta: La unidad {nextEta.vehicleId} se desvió de su ruta oficial.</strong>
          ) : (
            <span>
              Próxima unidad ({nextEta.vehicleId}):{" "}
              <strong>{Math.ceil((nextEta.etaSeconds ?? 0) / 60)} min</strong> · Confianza:{" "}
              {nextEta.confidence}
            </span>
          )
        ) : (
          <span>Esperando telemetría en vivo del paradero...</span>
        )}
      </div>
    </div>
  );
}
