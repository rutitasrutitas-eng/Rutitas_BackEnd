# Candidato: escrituras recurrentes restantes (`de195a6`)

**Proyecto:** Rutitas Backend.
**Rama:** `feature/recurring-writes-vehicles`.
**Commit de código y pruebas:** `de195a6` (`feat(recurring): add edit, cancel, booking and booking-cancel writes`), 08/12/2026.
**Contrato de referencia:** `specs/017-backend-recurring-bookings-contract/openapi-recurring-v03-candidate.yaml` (candidato, Gate SDD-1 NO APROBADO).
**Estado:** implementación local y pruebas verdes; sin push, merge, despliegue ni proveedores reales. No ratifica el contrato.

## 1. Alcance implementado

| Operación | Ruta | Bandera (por defecto `false`) | Resultado |
|---|---|---|---|
| `UPDATE_TRIP` | `PATCH /api/v1/trips/{tripInstanceId}` | `Recurring:EnableTripEdit` | Implementado y probado |
| `CANCEL_TRIP` | `POST /api/v1/trips/{tripInstanceId}/cancel` | `Recurring:EnableTripCancel` | Implementado y probado |
| `CREATE_BOOKING` | `POST /api/v1/trips/{tripInstanceId}/bookings` | `Recurring:EnableBookingCreate` | Implementado y probado |
| `CANCEL_BOOKING` | `POST /api/v1/bookings/{bookingId}/cancel` | `Recurring:EnableBookingCancel` | Implementado y probado |

Cada ruta responde `401` sin JWT, `404 NOT_FOUND` con su bandera apagada y exige `Idempotency-Key` (salvo la cancelación de reserva, que es sin cuerpo).

## 2. Reglas aplicadas

- **Edición:** solo `command=EDIT`; `expectedVersion` obligatorio; límites 1..4 asientos, precio 0..10000 MXN, duración 5..240 min, espera 0..10 min, horizonte de 30 días y cierre de reservas 10 minutos antes de la salida. Exige vehículo propio elegible y no permite editar una salida con reservas activas.
- **Reprogramación:** `ACTIVATE`, `PREPARE`, `DISCARD` y `reasonCode=RESCHEDULE` responden `409 RESCHEDULE_NOT_ENABLED`; el protocolo y la transferencia de reservas siguen sin decidirse y no se productizaron.
- **Cancelación de viaje:** propietario, `expectedVersion`, antes de la salida; cierra el viaje, cancela sus reservas activas y restituye capacidad en la misma transacción, con eventos y resultado durable.
- **Reserva:** el pasajero no puede reservar su propio viaje; se valida versión de condiciones aceptada, punto de recogida, duplicado activo, asientos disponibles y ventana de cierre. El precio se calcula en servidor.
- **Cancelación de reserva:** solo el pasajero propietario; restituye asientos exactamente una vez y registra evento.
- **Idempotencia:** recibo terminal por cuenta, entorno, intención derivada del credencial y huella canónica del comando; replay dentro de 7 días devuelve el resultado almacenado sin repetir la mutación; clave reutilizada con otro comando devuelve `409 IDEMPOTENCY_KEY_REUSED`.
- **Concurrencia:** transacciones con `ReadConcern.Snapshot` y `WriteConcern.WMajority`; guardas por conductor y vehículo; CAS sobre el documento observado.

## 3. Evidencia

TRX en `test-results/recurrentes-writes-de195a6/`:

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Architecture | 2 | 2 | 0 | 0 | `468A3B145B9F39C7798B4C64A29DFCE9F63C118302BA9486DFBA7F834C532311` |
| Contract | 9 | 9 | 0 | 0 | `1EA353A62FE3CC75D9B0585F9990145110DF001C21C2DA05EAB3EFC5893B8F69` |
| Unit | 441 | 441 | 0 | 0 | `677EAF0E4CCF388671627B6CE0905C12E2F02DC5CFBA7C5AF97CABCA4E14E7A7` |
| Security | 26 | 26 | 0 | 0 | `0F5180C2D4CD4FEA36EC014476BB7EB0285B3CCB1DC4200AE99197604C63839F` |
| Integration | 443 | 443 | 0 | 0 | `BC20F40E10C74D9B80869F1291691E949191C1617829D8D339DA0114340BC8F1` |
| **Total** | **921** | **921** | **0** | **0** | — |

Entorno: Windows, .NET SDK 10, MongoDB local 7 en replica sets `rs0` y `rs000000000001`, serialización local de xUnit por memoria (no cambia CI).

Pruebas nuevas: `RecurringWritesProductHttpTests` (flujo completo editar → reservar → cancelar reserva → cancelar viaje; replay; conflictos; banderas cerradas) y `RecurringMutationInputTests` (validación estricta de cuerpos).

## 4. Conteos

- Endpoints del runtime normal: **36**.
- Operaciones recurrentes de producto: **13/14** (falta únicamente `issueIdempotencyKeyCandidate`, cubierta por el incremento C08).
- Operaciones habilitadas por defecto: **0**.
- Operaciones ratificadas: **0**.
- Desplegadas en Azure con estas rutas: **0**.

## 5. Pendientes registrados

- Ratificación del contrato v0.3 y de la semántica de reprogramación.
- Política de emisión/rotación de credenciales de idempotencia (C08) y si debe exigirse que toda clave esté emitida por servidor.
- Retención y purga de recibos y eventos; búsqueda durable de resultado más allá de 7 días.
