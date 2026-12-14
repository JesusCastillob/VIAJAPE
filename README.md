# TransitRouting MaaS Platform (.NET 9 + React + PostGIS + Redis)

Plataforma de enrutamiento multimodal de transporte público con Clean Architecture, RAPTOR multi-criterio (hasta 2 transbordos y tarifas acumuladas), horarios en vivo, telemetría en tiempo real vía SignalR + Redis Backplane, pruebas unitarias/integración con Testcontainers y despliegue on-premise con Docker Compose.

## Estructura del Proyecto
- `TransitRouting.sln`: Solución .NET 9
- `src/Domain`: Entidades, servicios de dominio (`EtaCalculationService`), RAPTOR simple y multi-criterio con tarifas (`MultiCriteriaRaptorRouter`), políticas tarifarias (`StandardTransitFarePolicy`) y puertos.
- `src/Application`: Casos de uso (`EvaluateTelemetryUseCase`) y snapshot en memoria del grafo RAPTOR (`RaptorGraphSnapshot`).
- `src/Infrastructure`: Repositorio PostGIS (`PostGisTelemetryRepository`), almacén de desvíos en Redis (`RedisDeviationStateStore`), proveedor en memoria de RAPTOR (`PostgresRaptorGraphProvider`), overlay en vivo (`InMemoryLiveScheduleOverlay`) y simulador (`TransitTelemetrySimulatorService`).
- `src/WebApi`: Endpoints Minimal API (`/api/v1/telemetry/evaluate`, `/api/v1/routes/plan`), Hub SignalR (`/hubs/transit-live`), publicador `SignalREtaPublisher` y `Dockerfile`.
- `tests/TransitRouting.Domain.Tests`: Pruebas unitarias xUnit (RAPTOR, retrasos en vivo, cálculo de ETA).
- `tests/TransitRouting.Integration.Tests`: Pruebas de integración con Testcontainers (PostGIS, Redis) y `WebApplicationFactory` + `HubConnection`.
- `client-react`: Frontend React + TypeScript con `TransitLiveMap` (MapLibre GL + SignalR) y `RoutePlanWithLiveSync`.
- `deploy`: `docker-compose.yml`, `.env.example`, `nginx/nginx.conf`, `db/01-init.sql` y `scripts/transit_db_maintenance.sh`.

## Inicio Rápido On-Premise
```bash
cp deploy/.env.example deploy/.env
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d --build
```
