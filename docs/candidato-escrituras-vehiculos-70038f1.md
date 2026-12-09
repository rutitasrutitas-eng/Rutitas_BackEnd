# Candidato de escrituras con autoridad de vehículo

**Proyecto:** Rutitas Backend (este repositorio).
**Fecha:** 08/12/2026.
**Rama:** `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`) e independiente de `main`.
**Commit de código y pruebas:** `70038f1` — `feat(recurring): create trips against a server-side vehicle authority`.
**Estado:** implementación y pruebas locales; sin push, sin merge, sin despliegue. El contrato v0.3 sigue candidato y el **Gate SDD-1 permanece NO APROBADO**.

> Este documento demuestra qué código existe y qué se probó localmente. No declara la operación ratificada, habilitada por defecto, desplegada en Azure ni acreditada desde Android.

## 1. Alcance del incremento

Se productiza **una** de las seis escrituras recurrentes pendientes:

| Operación | Método y ruta | operationId del contrato v0.3 |
|---|---|---|
| Crear ocurrencia de viaje | `POST /api/v1/published-routes/{publishedRouteId}/trips` | `createTripInstanceCandidate` |

La elegibilidad del vehículo se resuelve en el servidor contra la colección `vehicles`, con la forma del contrato candidato `VehiclePublic` más propietario y estado de revisión. El cuerpo de la petición **no** puede declarar marca, modelo, color ni asientos: solo envía `vehicleId` y el servidor decide.

Campos de `vehicles` usados por el adaptador candidato:

```text
_id, ownerUserId, make, model, color, enabledPassengerSeats, status
```

El adaptador solo lee. No crea, actualiza, aprueba ni revisa vehículos: el flujo de registro/documentos de `005-conductores-documentos` sigue pendiente y no ratificado.

## 2. Reglas aplicadas y decisiones respetadas

- Propietario del vehículo debe coincidir con el `sub` del JWT.
- `status` debe ser exactamente `verified`; `pending_review`, `rejected`, `inactive` y cualquier otra variante se rechazan.
- `enabledPassengerSeats` debe estar en 1..4 según el contrato candidato.
- La capacidad solicitada debe ser 1..4 y no exceder los asientos habilitados del vehículo.
- La publicación debe existir, pertenecer al actor y estar `PUBLISHED`.
- Se valida el día de recurrencia cuando la publicación es recurrente.
- Se validan los puntos de recogida contra los de la publicación.
- Se aplican límites de `TripScheduleRules.ValidLimits` (duración, espera, importe) y el horizonte de fechas.
- Conflictos de conductor/vehículo y ocurrencia duplicada devuelven `409`.
- Idempotencia por recibo terminal ligado a cuenta, entorno, intención y huella canónica del cuerpo.
- **Reprogramación:** `mode` distinto de `SCHEDULED` devuelve `409 RESCHEDULE_NOT_ENABLED`; `replacesTripInstanceId` se rechaza con `400`. La decisión de protocolo sigue abierta y no se inventó.

## 3. Qué se agregó

| Archivo | Responsabilidad |
|---|---|
| `Rutitas.Domain/Vehicles/VehicleEligibility.cs` | Regla pura de elegibilidad: propietario, estado verificado, asientos y campos públicos |
| `Rutitas.Application/Interfaces/IVehicleEligibilityAuthority.cs` | Puerto de resolución de elegibilidad en servidor |
| `Rutitas.Infrastructure/Repositories/MongoVehicleEligibilityAuthority.cs` | Adaptador candidato sobre la colección `vehicles` |
| `Rutitas.Application/RecurringTrips/TripCreationContracts.cs` | Parser estricto de `CreateTripInstanceRequest` |
| `Rutitas.Api/Services/MongoRecurringTripWriteStore.cs` | Persistencia transaccional, recibos de idempotencia y guardas de conductor/vehículo |
| `Rutitas.Api/Controllers/PublishedRoutesController.cs` | Handler `CreateTrip`, guardado por `Recurring:EnableWrites` |
| `Rutitas.Api/Program.cs` | Registro de dependencias candidatas |
| `tests/Rutitas.UnitTests/VehicleEligibilityTests.cs` | 15 casos de regla pura |
| `tests/Rutitas.IntegrationTests/TripCreationProductHttpTests.cs` | Flujo HTTP completo, replay, conflictos y bandera apagada |

Cambios de inventario: el runtime normal pasa de 25 a **26** rutas registradas y de 8 a **9** operaciones recurrentes de producto. La ruta nueva responde `404 NOT_FOUND` con `Recurring:EnableWrites=false` y `401` sin JWT.

## 4. Evidencia local (SHA `70038f1`)

Compilación: `dotnet build Rutitas.Api/Rutitas.Api.slnx -c Release` — 0 advertencias, 0 errores.

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Rutitas.ArchitectureTests | 2 | 2 | 0 | 0 | `AC86227035CE3A0D2D27E55EFFBA4C7A6190C3D6A5D4C95F8E2CE6B639CFDDDA` |
| Rutitas.ContractTests | 9 | 9 | 0 | 0 | `9D8411E40B6B91B0CBF9113F71CEC201922DD4DD9058B8E414C495346C05881B` |
| Rutitas.UnitTests | 372 | 372 | 0 | 0 | `5DB79A39A925C0BB666554503BC93A93CECBCF3E0B378725D0986FD6CE1483DA` |
| Rutitas.SecurityTests | 26 | 26 | 0 | 0 | `ABE8C5866E9054A98B05007A3BEEAB19C7373C8D91623999B2124C0C9FD38666` |
| Rutitas.IntegrationTests | 439 | 439 | 0 | 0 | `FC726489DD4DC7C6DBE900D1DB023EE635DF32DA9755F68E1E4D74AA2FC0DC5D` |
| **Total** | **848** | **848** | **0** | **0** | — |

TRX en `test-results/recurring-writes-vehicles-70038f1/`. Entorno: Windows, .NET SDK `10.0.404`, MongoDB local `7.0`, replica sets `rs0` (27018) y `rs000000000001` (27032). La integración usa la mitigación local ya documentada de serialización por memoria en `bin/Release/net10.0/xunit.runner.json`, sin commit.

### 4.1 Casos nuevos de integración

`TripCreationProductHttpTests` demuestra:

1. `401` anónimo antes de ejecutar el handler.
2. `201` con JWT y vehículo verificado; respuesta `OWNER`, estado `SCHEDULED`, vehículo público tomado del servidor y `no-store`.
3. Persistencia en `recurringTrips`, recibo en `recurringTripCreationReceipts` y dos guardas en `recurringTripGuards`.
4. Lectura posterior por `GET /api/v1/trips/{tripInstanceId}` y por la lista de la publicación.
5. Replay con la misma clave y cuerpo: mismo `tripInstanceId`, `Idempotency-Replayed: true`, sin segunda ocurrencia.
6. Reutilización de clave con cuerpo distinto: `409 IDEMPOTENCY_KEY_REUSED`.
7. Misma publicación y salida: `409 DUPLICATE_TRIP_OCCURRENCE`.
8. Capacidad mayor a los asientos verificados: `409 VEHICLE_NOT_ELIGIBLE`.
9. Vehículo de otra cuenta: `409 VEHICLE_NOT_ELIGIBLE`.
10. `mode=PREPARED`: `409 RESCHEDULE_NOT_ENABLED`.
11. Otra cuenta autenticada: `404 NOT_FOUND`.
12. Bandera apagada: `404 NOT_FOUND` y cero documentos escritos.

## 5. Separación de estados

| Dimensión | Estado |
|---|---|
| Implementado en código local | Sí, commit `70038f1` |
| Probado localmente | Sí, 848/848 |
| Disponible en Azure | **No**; esta rama no se desplegó y las banderas siguen apagadas por defecto |
| Acreditado desde Android | **No**; no hay repositorio móvil en este espacio |
| Ratificado por autoridad humana | **No**; Gate SDD-1 NO APROBADO |

## 6. Decisiones y bloqueos que permanecen abiertos

- Registro y revisión de vehículos (`005-conductores-documentos`): no implementados; el estado `verified` debe provenir de un flujo aprobado.
- Elegibilidad del conductor (documentos, licencia, antecedentes) no definida.
- Protocolo de reprogramación (`PREPARED`/`ACTIVATE`/`DISCARD`) y eventual transferencia de reservas: decisión abierta.
- Las cinco operaciones restantes (`UPDATE_TRIP`, `CANCEL_TRIP`, `CREATE_BOOKING`, `CANCEL_BOOKING`, emisión de claves de idempotencia) siguen sin productizar.
- C08 (autoridad de capacidad/saldo y emisor de claves) sin decisión.
- URL pública HTTPS de Azure Testing no registrada; bundle `Rutitas_6567172_AzureTesting.bundle` ausente del espacio de trabajo.
- La validación remota autenticada de las siete lecturas sigue pendiente con Ulises; el gateway de Testing bloquea `GET /api/v1/users/me`.
- Matriz maestra de 37 operaciones pendiente de la reconciliación de Byron.

## 7. Límites

- Evidencia local, no de CI por SHA ni de Azure.
- El contrato v0.3 no está ratificado; la implementación es retrospectiva.
- La colección `vehicles` no tiene aún flujo de alta ni de revisión; los datos de prueba son sintéticos.
- No hubo push, merge, despliegue, llamadas a proveedores reales ni cambios de infraestructura.
- No se modificó ni commiteó `opencode.json`.
