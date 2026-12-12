# Trazabilidad de las 14 operaciones recurrentes v0.3

**Proyecto:** Rutitas Backend (este repositorio).
**Fecha del informe:** 08/12/2026.
**SHA evaluado (matriz original):** `fdab5f08f7a60946700f502f9945850cbc1880a0`.
**Incrementos posteriores:** `70038f1` (viajes con autoridad de vehículo, sección 9), `1fb8ac8` (registro y selector de vehículos, sección 10), `de195a6` (escrituras recurrentes restantes, sección 11) y `f3162c3` (emisión C08, sección 12). La rama vigente es `feature/recurring-writes-vehicles`.
**Candidato de siete lecturas:** `dff12a4f7e30b7f000a74a01316f97d6a9c95551`, comparado contra la base desplegada `8b466256e7cee7400f6c83becab6566df1490cfd`; evidencia en [`docs/candidato-siete-lecturas-dff12a4.md`](candidato-siete-lecturas-dff12a4.md).
**Rama:** `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`) e independiente de `main`.
**Contrato de referencia:** `specs/017-backend-recurring-bookings-contract/openapi-recurring-v03-candidate.yaml`, 14 operaciones, fecha 01/12/2026, commit documental `41ce2b8`, estado **candidato NO IMPLEMENTADO / Gate SDD-1 NO APROBADO**.
**Estado de esta entrega:** implementación y pruebas locales; sin push, sin merge, sin despliegue, sin proveedores reales. No ratifica el contrato ni sustituye la aceptación humana.

> El contrato v0.3 es un candidato. Este informe demuestra qué código existe y qué se probó localmente; **no** declara funcionalidad aprobada ni habilitada por defecto. El despliegue de la revisión base `8b46625` en Azure se registra como reporte humano de Uli, no como verificación de este repositorio ni como habilitación de los endpoints recurrentes.

## 1. Conteos separados (no mezclar)

> Los conteos de esta sección corresponden a `fdab5f0`. Los incrementos posteriores actualizan los totales en las secciones 9 y 10; no se reescribe la evidencia histórica.

| Categoría | Cantidad | Detalle |
|---|---:|---|
| Operaciones del contrato v0.3 | 14 | 11 de v0.2 + 3 añadidas en v0.3 |
| Operaciones recurrentes que existen en código (producto o laboratorio) | 14/14 | 8 en controlador de producto + 6 en controladores de laboratorio |
| Operaciones recurrentes en el runtime normal de producto | **8** | 6 GET + 2 escrituras (`POST`, `PATCH`) |
| Operaciones recurrentes con prueba de comportamiento en ruta de producto | **8** | `PublicationCreationProductHttpTests` + `PublishedRoutesRuntimeHttpTests` |
| Operaciones recurrentes habilitadas **por defecto** | **0** | `Recurring:EnableReads=false` y `Recurring:EnableWrites=false` |
| Operaciones recurrentes solo de laboratorio (no registradas en runtime normal) | **6** | Controladores `[NonController]`, inyectados solo por fábricas de prueba |
| Operaciones recurrentes publicadas y habilitadas en Azure | **0** | `8b46625` desplegado según reporte de Uli; banderas por defecto `false`; candidato `dff12a4f` no desplegado |
| Operaciones recurrentes ratificadas | **0** | Gate SDD-1 NO APROBADO |
| Endpoints totales del runtime normal documentado | 25 | Ver `BackendHttpInventoryTests.RuntimeOperations` |
| Endpoints totales registrados en la revisión desplegada | 25 (reporte) | Habilitación efectiva remota no verificada desde este repositorio |

Lectura correcta: **8/14** recorren la ruta de producto y están probadas cuando se encienden sus banderas; **6/14** existen solo como laboratorio; **14/14** tienen código, pero **0/14** está habilitado por defecto o ratificado. No debe reportarse “14/14 implementadas en producción”.

## 2. Matriz operación por operación

Leyenda de origen:
- **Base**: ya estaba en el SHA base `8b46625` (commit de lectura `3bd4f13`, 07/12/2026).
- **Nueva**: introducida en esta entrega por `fdab5f0` (08/12/2026).
- **Lab**: código experimental previo, `[NonController]`, no forma parte del runtime normal.

| # | operationId | Método y ruta (`/api/v1`) | Origen | Runtime | Guardia / autorización | Implementación | Contrato v0.3 | Prueba de comportamiento | Resultado |
|---:|---|---|---|---|---|---|---|---|---|
| 1 | `listPublishedRoutesCandidate` | `GET /published-routes` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` + `scope`/paginación | `PublishedRoutesController.List` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` y `ReadsUseProductAuthentication…` | PASS |
| 2 | `createPublishedRouteCandidate` | `POST /published-routes` | Nueva (`fdab5f0`) | Producto | JWT + `Recurring:EnableWrites` + `Idempotency-Key` + autoridad de cuenta/ titularidad | `PublishedRoutesController.Create` | 01/12/2026 `41ce2b8` | `PublicationCreationProductHttpTests.CreatePersists…` y `WritesStayDisabled…` | PASS |
| 3 | `listTripInstancesCandidate` | `GET /published-routes/{publishedRouteId}/trips` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` + rango de fechas/paginación | `PublishedRoutesController.Trips` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` | PASS |
| 4 | `createTripInstanceCandidate` | `POST /published-routes/{publishedRouteId}/trips` | Lab | **No registrado** | Solo entorno `Testing` + inyección explícita de controlador; `[NonController]` | `FunctionalTripsController` (`CREATE_TRIP`) | 01/12/2026 `41ce2b8` | `Functional01TripsHttpTests` (23 casos) | PASS (lab) |
| 5 | `getTripInstanceCandidate` | `GET /trips/{tripInstanceId}` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` | `PublishedRoutesController.Trip` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` | PASS |
| 6 | `updateTripInstanceCandidate` | `PATCH /trips/{tripInstanceId}` | Lab | **No registrado** | Solo `Testing` + inyección explícita; `[NonController]` | `FunctionalTripsController` (`UPDATE_TRIP`) | 01/12/2026 `41ce2b8` | `Functional01TripsHttpTests` (`EditVersionAndHistoricalReplay`) | PASS (lab) |
| 7 | `createBookingCandidate` | `POST /trips/{tripInstanceId}/bookings` | Lab | **No registrado** | Solo `Testing` + inyección explícita; `[NonController]` | `FunctionalTripsController` (`CREATE_BOOKING`) | 01/12/2026 `41ce2b8` | `Functional01TripsHttpTests` + `C0804AtomicBookingLabTests` (8) | PASS (lab) |
| 8 | `listDriverTripBookingsCandidate` | `GET /trips/{tripInstanceId}/bookings` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` + proyección por rol | `PublishedRoutesController.Bookings` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` | PASS |
| 9 | `listMyBookingsCandidate` | `GET /bookings/me` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` + identidad del JWT | `PublishedRoutesController.MyBookings` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` | PASS |
| 10 | `cancelBookingCandidate` | `POST /bookings/{bookingId}/cancel` | Lab | **No registrado** | Solo `Testing` + inyección explícita; `[NonController]` | `FunctionalTripsController` (`CANCEL_BOOKING`) | 01/12/2026 `41ce2b8` | `Functional01TripsHttpTests` + `C0804AtomicBookingLabTests` | PASS (lab) |
| 11 | `updatePublishedRouteCandidate` | `PATCH /published-routes/{publishedRouteId}` | Nueva (`fdab5f0`) | Producto | JWT + `Recurring:EnableWrites` + `Idempotency-Key` + `expectedVersion` + titularidad | `PublishedRoutesController.Update` | 01/12/2026 `41ce2b8` | `PublicationCreationProductHttpTests.UpdateIsOwnerOnly…` | PASS |
| 12 | `getPublishedRouteCandidate` | `GET /published-routes/{publishedRouteId}` | Base (`3bd4f13`) | Producto | JWT + `Recurring:EnableReads` + visibilidad por propietario | `PublishedRoutesController.Detail` | 01/12/2026 `41ce2b8` | `PublishedRoutesRuntimeHttpTests.SixReads…` | PASS |
| 13 | `cancelTripCandidate` | `POST /trips/{tripInstanceId}/cancel` | Lab | **No registrado** | Solo `Testing` + inyección explícita; `[NonController]` | `FunctionalTripsController` (`CANCEL_TRIP`) | 01/12/2026 `41ce2b8` | `RecurringIntegratedLab02Tests` (8) | PASS (lab) |
| 14 | `issueIdempotencyKeyCandidate` | `POST /idempotency/keys` | Lab | **No registrado** | Solo `Testing` + inyección explícita; `[NonController]` | `IsolatedIdempotencyController` | 01/12/2026 `41ce2b8` | `Functional01IssuerHttpTests` (20) + `C0805IssuerRecoveryTests` (18) | PASS (lab) |

## 3. Pruebas y evidencia

### 3.1 Comando de compilación

```powershell
dotnet build Rutitas.Api/Rutitas.Api.slnx -c Release
```

Resultado en el árbol de trabajo actual: **0 advertencias, 0 errores** (15,63 s). Los conteos de la sección 3.3 corresponden al código de `fdab5f0`; el candidato `dff12a4f` añade el correctivo no-store y sus pruebas, por lo que su regresión completa sigue pendiente. El único cambio local no confirmado es `opencode.json`; no se modificó ni se commiteó.

### 3.2 Comandos por suite (idénticos a `.github/workflows/ci.yml`)

```powershell
dotnet test <proyecto> -c Release --no-build --no-restore `
  --logger "trx;LogFileName=<Suite>.trx" `
  --results-directory test-results/<Suite> `
  --collect:"XPlat Code Coverage"
```

Replica sets locales requeridos, igual que CI:

```powershell
docker run -d --name rutitas-delete001-ci -p 127.0.0.1:27018:27017 mongo:7.0 --replSet rs0 --bind_ip_all
docker exec rutitas-delete001-ci mongosh --quiet --eval "rs.initiate({_id:'rs0',members:[{_id:0,host:'localhost:27017'}]})"

docker run -d --name rutitas-authrev019a-ci -p 127.0.0.1:27032:27017 mongo:7.0 --replSet rs000000000001 --bind_ip_all
docker exec rutitas-authrev019a-ci mongosh --quiet --eval "rs.initiate({_id:'rs000000000001',members:[{_id:0,host:'localhost:27017'}]})"

$env:RUTITAS_DELETE001_TEST_MONGO='mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0'
$env:RUTITAS_AUTHREV019A_MONGO='mongodb://127.0.0.1:27032/?directConnection=true&replicaSet=rs000000000001'
```

### 3.3 Resultados y TRX (SHA `fdab5f0`)

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Rutitas.ArchitectureTests | 2 | 2 | 0 | 0 | `C573D94239EFF757366DD4EC4BB8CF53984E694B5F2A9520A0FBB13C20437215` |
| Rutitas.ContractTests | 9 | 9 | 0 | 0 | `D92FE8E5BD69A3688DE98B81554BFD033F93B87A7E606F1F487B61BC25F79908` |
| Rutitas.IntegrationTests | 433 | 433 | 0 | 0 | `368C23F83F6F9E38AB4857CD5ECBFB8692A3702B0F55EE1156128B051F99656E` |
| Rutitas.SecurityTests | 26 | 26 | 0 | 0 | `DCF920E4FECA8582DC5ABC5322C7CCD27160C4AB76DFA9B1246608CAD2C9FC71` |
| Rutitas.UnitTests | 357 | 357 | 0 | 0 | `CCDAA24638EC6CC38BB16E5A89EED0EF15E7AC6AFE14812765FBE173BDC651D1` |
| **Total** | **827** | **827** | **0** | **0** | — |

Entorno de ejecución: Windows, .NET SDK `10.0.404`, Docker `25.0.2`, MongoDB `7.0.45`, fecha `2026-12-08` (integración de 11:21:43 a 11:24:25, hora local `-06:00`).

**Mitigación local de memoria:** el host paralelo de integración agotó los 16 GB de la máquina y xUnit abortó con “Out of memory”. Para obtener evidencia verde se colocó, solo en `bin/Release/net10.0/` y sin commit, un `xunit.runner.json` con `parallelizeTestCollections=false` y `maxParallelThreads=1`. Esto no cambia el producto ni la configuración de CI; CI usa la paralelización por defecto. La evidencia es reproducible con esa condición documentada.

### 3.4 Cobertura de comportamiento de las operaciones de producto

| Operación | Caso de prueba | Qué demuestra |
|---|---|---|
| Crear publicación | `CreatePersistsReplaysAndRejectsKeyReuseInLocalReplicaSet` | 401 anónimo, 201 con JWT, persistencia en `recurringPublications`, recibo en `recurringPublicationCreationReceipts`, replay con la misma clave, 409 al reutilizar clave, 400 por cuerpo inválido y clave faltante |
| Editar publicación | `UpdateIsOwnerOnlyVersionedIdempotentAndReplaysInLocalReplicaSet` | 200 del propietario, replay idempotente, 409 por versión obsoleta, no-op que conserva versión, 404 para propietario ajeno |
| Lecturas (6) | `SixReadsReturnScopedProjectionsFromLocalMongo` | Proyecciones acotadas por actor y datos sembrados en MongoDB local |
| Banderas | `ReadsUseProductAuthenticationAndFlagWithoutEnablingWrites`, `WritesStayDisabledUnlessTheRuntimeOptsIn` | 401 sin JWT, 404 con banderas apagadas, escrituras no habilitadas por lecturas |
| Inventario | `BackendHttpInventoryTests.NormalRuntimeOnlyRegistersDocumentedOperations` | Las 25 rutas de producto, ni más ni menos, incluidos `POST`/`PATCH` de publicaciones |

### 3.5 Candidato de siete lecturas (`8b46625 → dff12a4f`)

| Corrida focalizada | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| `ApiFlowTests` (no-store y sesión) | 8 | 8 | 0 | 0 | `D9818F25B05258EBC3CF98CE783765844F2DC05D5EE6AC60E1D9778DED65941E` |
| `PublishedRoutesRuntimeHttpTests` (siete lecturas y banderas) | 3 | 3 | 0 | 0 | `7B6640BA4E1ED65A499CFD54504C2A4A7B1CF1C94BE76BF7F2AFC9E2064CE2CF` |
| `WritesStayDisabledUnlessTheRuntimeOptsIn` | 1 | 1 | 0 | 0 | `9083FEBB0B69639E460D8878A9F75D095CCAA4A040BFF118F6CDEC1DEB83D9FE` |
| **Total** | **12** | **12** | **0** | **0** | — |

El diff `8b46625..dff12a4` suma 12 archivos, 1166 inserciones y 33 eliminaciones. El correctivo atómico no-store es `dff12a4` (2 archivos, 50 inserciones). Las escrituras de publicación viajan en el candidato pero permanecen apagadas por defecto; la evidencia HTTP muestra `404`/`405` para mutaciones. La regresión e integración completas del candidato siguen pendientes. Detalle en [`docs/candidato-siete-lecturas-dff12a4.md`](candidato-siete-lecturas-dff12a4.md).

## 4. Bloqueos de las 6 operaciones restantes

Estas operaciones no se exponen en el runtime de producto porque faltan decisiones de negocio/seguridad que no pueden inventarse:

| Operación | Decisión faltante | Responsable | Evidencia requerida para desbloquear |
|---|---|---|---|
| `CREATE_TRIP` | Autoridad de vehículo/conductor y elegibilidad; procedencia del catálogo | Producto + Seguridad | Spec aprobada de conductor/vehículo y regla de elegibilidad verificable en servidor |
| `UPDATE_TRIP` | Política de ocurrencia, zona horaria, capacidad e histórico | Producto | Regla de ocurrencia y límites de edición aprobados |
| `CANCEL_TRIP` | Efecto sobre reservas activas, saldo y ventana de cancelación | Producto | Política de cancelación y restitución aprobada |
| `CREATE_BOOKING` | Autoridad de capacidad/saldo (C08) y clave de firma emitida por servidor | Producto + Seguridad | Diseño C08 aprobado y gestión de claves |
| `CANCEL_BOOKING` | Restitución única, concurrencia y estados terminales | Producto | Regla de restitución y reconciliación aprobada |
| `POST /idempotency/keys` | Retención, tombstones, recuperación y rotación de claves | Seguridad + Producto | Política de idempotencia y claves aprobada |

Las propuestas C08 de recuperación/reconciliación son documentos separados; no están ratificadas y no se presentan como comportamiento de producto.

## 5. Qué prueba el código y qué debe evidenciar Ulises

**Este repositorio prueba (local):**
- Registro de las 25 rutas de producto y ausencia de las 6 de laboratorio en runtime normal.
- Rechazo 401 sin JWT; 403/404 por autorización y visibilidad.
- Banderas independientes y apagadas por defecto.
- Validación estricta de JSON, `Idempotency-Key`, límites de cuerpo y versión.
- Idempotencia por recibo y replay; conflicto por reutilización de clave.
- Transacción con `ReadConcern.Snapshot` y `WriteConcern.WMajority` en replica set local.
- Actualización condicional y conflicto de versión.
- Persistencia y lecturas en MongoDB local.

**Uli informó (reporte humano del 08/12/2026, no verificado aquí):**
- `8b46625` desplegado en Azure Container Apps; revisión saludable acreditada antes del último cambio de escalado.
- Configuración actual: mínimo 0, máximo 1 réplica.

**Uli debe evidenciar además (no lo prueba este repositorio):**
- Verificación de salud posterior al último cambio de escalado.
- Topología de replica set administrado y persistencia real.
- TLS/HSTS en el borde, certificados y terminación.
- Balanceo de carga y health checks reales.
- Observabilidad: logs, métricas, trazas y alertas configuradas y verificadas.
- Pipeline CD, secretos, permisos de despliegue y rollback.
- Copias de seguridad/restauración y límites de costo.
- Llamadas a proveedores reales (no se hicieron) y cumplimiento de TLS.
- Habilitación efectiva de los endpoints recurrentes (hoy: 0 habilitados); `dff12a4f` no está desplegado.

## 6. Agentes y skills

- **Configurados:** 5 subagentes (`backend-arquitecto`, `backend-revisor-calidad`, `backend-revisor-contratos`, `backend-revisor-sdd`, `backend-revisor-seguridad`) y 5 skills (`backend-analizar-arquitectura`, `backend-crear-especificacion`, `backend-crear-plan`, `backend-desglosar-tareas`, `backend-validar-coherencia-sdd`), todos de solo lectura y con `webfetch`/`websearch`/`task` denegados.
- **Utilizados en esta entrega:** ninguno. La implementación y las pruebas se ejecutaron directamente; no se invocaron subagentes ni skills para programar.

## 7. Advertencia sobre Móvil

No existe un repositorio móvil en este espacio de trabajo. Cualquier resultado de Móvil es no verificable aquí y **no debe atribuirse a este repositorio Backend**. Este informe solo cubre Backend.

## 8. Limitaciones del informe

- El contrato v0.3 sigue siendo candidato y no ratificado; la implementación es retrospectiva respecto de un contrato no aprobado.
- La evidencia es local (Windows + Docker); no hay run de CI por SHA ni despliegue remoto en esta entrega.
- El TRX de integración requirió serialización local por memoria; CI no usa esa mitigación.
- Los conteos de las 6 operaciones de laboratorio son pruebas de laboratorio, no de producto.
- No se hicieron push, merge, despliegue, llamadas a proveedores reales ni cambios de infraestructura.

## 9. Incremento posterior: escritura de viajes con autoridad de vehículo (`70038f1`)

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`). La matriz de las secciones 1 a 8 describe el estado de `fdab5f0`; este apartado registra el incremento posterior y no reescribe la evidencia anterior.

- `createTripInstanceCandidate` (`POST /published-routes/{publishedRouteId}/trips`) pasa de **solo laboratorio** a **producto guardado**: existe en el runtime normal, responde `404` con `Recurring:EnableWrites=false` y `401` sin JWT.
- La elegibilidad del vehículo se resuelve en servidor contra `vehicles` (propietario, `status=verified`, asientos 1..4); el cliente no puede declarar marca, modelo, color ni asientos. El registro/revisión de vehículos sigue pendiente y no ratificado.
- La reprogramación sigue fuera de alcance: `mode` distinto de `SCHEDULED` devuelve `409 RESCHEDULE_NOT_ENABLED`.
- Conteos actualizados de este incremento: operaciones recurrentes de producto **9/14**; operaciones recurrentes probadas en ruta de producto **9/14**; endpoints del runtime normal **26**; operaciones habilitadas por defecto **0**; operaciones ratificadas **0**.
- Evidencia: Architecture 2/2, Contract 9/9, Unit 372/372, Security 26/26, Integration 439/439; total **848/848**, 0 fallidas, 0 omitidas. TRX en `test-results/recurring-writes-vehicles-70038f1/`; SHA-256 y detalle en [`docs/candidato-escrituras-vehiculos-70038f1.md`](candidato-escrituras-vehiculos-70038f1.md).
- Las cinco escrituras restantes y la emisión de claves de idempotencia siguen bloqueadas por las decisiones de la sección 4 (C08, cancelación/restitución, reprogramación y registro de vehículos).
- Sin push, merge, despliegue, Azure ni cambios de infraestructura. `opencode.json` se preservó sin commit.

## 10. Incremento posterior: registro y selector de vehículos (`1fb8ac8`)

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`. Commit de código y pruebas `1fb8ac8` (`feat(vehicles): add driver registry, eligible selector and authorized accreditation`). La matriz de las secciones 1 a 8 describe `fdab5f0`; la sección 9 describe `70038f1`; este apartado registra el incremento vigente.

- Se agregan **seis operaciones** al runtime normal, fuera del contrato recurrente de 14: `GET /vehicles/me`, `POST /vehicles`, `PATCH /vehicles/{vehicleId}`, `DELETE /vehicles/{vehicleId}`, `GET /admin/vehicles` y `PATCH /admin/vehicles/{vehicleId}/accreditation`.
- El conductor registra solo `make`, `model`, `color` y `declaredPassengerSeats` (1..4). El propietario sale del JWT. `status` y `enabledPassengerSeats` solo los fija la acreditación administrativa; un cuerpo que los incluya devuelve `400 INVALID_REQUEST`.
- En Testing, Ulises es el acreditador autorizado mediante una cuenta `admin` aprovisionada fuera del registro público. La autorización se valida contra el claim `role` y contra la cuenta persistida.
- El selector `scope=eligible` devuelve únicamente vehículos propios `verified` con la proyección `vehicleId`, `make`, `model`, `color`, `enabledPassengerSeats`; la lista vacía es válida.
- La revocación es inmediata e idempotente: `scope=eligible` queda vacío y una nueva creación de viaje devuelve `409 VEHICLE_NOT_ELIGIBLE`.
- Edición y acreditación usan `expectedVersion`; una versión obsoleta devuelve `409 VERSION_CONFLICT`. Un vehículo ajeno responde `404 NOT_FOUND`.
- Banderas nuevas e independientes, por defecto `false`: `Vehicles:EnableReads`, `Vehicles:EnableWrites`, `Vehicles:EnableAccreditation`. Con la bandera apagada la ruta responde `404 NOT_FOUND`; sin JWT, `401`.
- Conteos actualizados: endpoints del runtime normal **32**; operaciones recurrentes de producto **9/14**; operaciones recurrentes probadas en ruta de producto **9/14**; operaciones habilitadas por defecto **0**; operaciones ratificadas **0**; desplegadas en Azure **0**.
- Evidencia local: Architecture 2/2, Contract 9/9, Unit 408/408, Security 26/26, Integration 441/441; total **886/886**, 0 fallidas, 0 omitidas. TRX en `test-results/vehiculos-1fb8ac8/`; SHA-256 y detalle en [`docs/candidato-vehiculos-1fb8ac8.md`](candidato-vehiculos-1fb8ac8.md). Contrato candidato en [`specs/018-vehiculos-conductor/`](../specs/018-vehiculos-conductor/spec.md).
- El flujo documental de `005-conductores-documentos`, la elegibilidad del conductor y la retención de datos del vehículo siguen pendientes y no ratificados.
- Sin push, merge, despliegue, Azure, proveedores reales ni cambios de infraestructura. `opencode.json` se preservó sin commit.

## 11. Incremento posterior: escrituras recurrentes restantes (`de195a6`)

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`. Commit de código y pruebas `de195a6` (`feat(recurring): add edit, cancel, booking and booking-cancel writes`). Las secciones 9 y 10 describen `70038f1` y `1fb8ac8`; este apartado registra el incremento vigente.

- Las cuatro escrituras restantes del contrato pasan de **solo laboratorio** a **producto guardado**, cada una con su bandera por defecto `false`: `PATCH /trips/{tripInstanceId}` (`Recurring:EnableTripEdit`), `POST /trips/{tripInstanceId}/cancel` (`Recurring:EnableTripCancel`), `POST /trips/{tripInstanceId}/bookings` (`Recurring:EnableBookingCreate`) y `POST /bookings/{bookingId}/cancel` (`Recurring:EnableBookingCancel`).
- Se aplican los límites ratificados: capacidad 1..4 sin exceder asientos habilitados del vehículo, precio 0..10000 MXN, horizonte de 30 días, duración 5..240 min, espera 0..10 min y cierre de reservas 10 minutos antes de la salida.
- La cancelación de viaje cierra la salida, cancela reservas activas y restituye capacidad exactamente una vez en la misma transacción. La cancelación de reserva restituye asientos y registra evento; ambas son idempotentes y conservan historial.
- La reprogramación sigue fuera de alcance: `ACTIVATE`/`PREPARE`/`DISCARD` y `reasonCode=RESCHEDULE` responden `409 RESCHEDULE_NOT_ENABLED`. No se adoptó el comportamiento de laboratorio que cancela reservas al reprogramar.
- Conteos actualizados: endpoints del runtime normal **36**; operaciones recurrentes de producto **13/14**; operaciones habilitadas por defecto **0**; operaciones ratificadas **0**; desplegadas en Azure **0**.
- Evidencia local: Architecture 2/2, Contract 9/9, Unit 441/441, Security 26/26, Integration 443/443; total **921/921**, 0 fallidas, 0 omitidas. TRX en `test-results/recurrentes-writes-de195a6/`; SHA-256 y detalle en [`docs/candidato-escrituras-recurrentes-de195a6.md`](candidato-escrituras-recurrentes-de195a6.md).
- Sin push, merge, despliegue, Azure, proveedores reales ni cambios de infraestructura. `opencode.json` se preservó sin commit.

## 12. Incremento posterior: emisión de credenciales C08 (`f3162c3`)

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`. Commit de código y pruebas `f3162c3` (`feat(idempotency): issue and enforce server-side idempotency credentials`). Este apartado registra el incremento vigente.

- `issueIdempotencyKeyCandidate` (`POST /idempotency/keys`) pasa de **solo laboratorio** a **producto guardado**, con JWT, rate limit y bandera `Recurring:EnableIdempotencyIssue` por defecto `false`.
- La credencial es opaca y determinista (`rt1.<hmac-sha256>`), derivada con `Recurring:IdempotencyKeySecret` (mínimo 32 caracteres, nunca versionado); solo se persiste su digesto. Reemitir los mismos parámetros devuelve la misma credencial y admisión sin renovar; parámetros distintos devuelven `409 IDEMPOTENCY_INTENT_CONFLICT`.
- Admisión de 24 horas. Pasada la admisión, un resultado terminal registrado se reproduce sin repetir la mutación; una mutación nueva devuelve `409 IDEMPOTENCY_ADMISSION_EXPIRED`. La reutilización cruzada de una credencial emitida devuelve `409 IDEMPOTENCY_KEY_REUSED` y se verifica dentro de la transacción de las siete escrituras.
- Conteos actualizados: endpoints del runtime normal **37**; operaciones recurrentes de producto **14/14**; operaciones C08 implementadas **1/3** (las dos propuestas de recuperación/reconciliación siguen separadas y no ratificadas); operaciones habilitadas por defecto **0**; operaciones ratificadas **0**; desplegadas en Azure **0**.
- Evidencia local: Architecture 2/2, Contract 9/9, Unit 458/458, Security 26/26, Integration 445/445; total **940/940**, 0 fallidas, 0 omitidas. TRX en `test-results/recurrentes-c08-f3162c3/`; SHA-256 y detalle en [`docs/candidato-c08-f3162c3.md`](candidato-c08-f3162c3.md).
- Pendientes: firma/rotación/custodia del secreto, revocación (sin ruta en el contrato), purga y búsqueda durable más allá de 7 días, y si toda clave debe ser emitida por servidor. Hoy las claves no registradas siguen admitiéndose para no romper el contrato candidato.
- Sin push, merge, despliegue, Azure, proveedores reales ni cambios de infraestructura. `opencode.json` se preservó sin commit.

## 13. Matriz vigente: 14 operaciones, C08 y dos recuperaciones

Fecha 08/12/2026. Código probado en `b996213` (incluye `70038f1`, `1fb8ac8`, `de195a6` y `f3162c3`). Contrato candidato `41ce2b8`; Gate SDD-1 **NO APROBADO**. Todas las banderas siguen en `false` por defecto.

**Actualización 09/12/2026:** C08-R1/R2 implementadas en `e01c92f`; véase §14.

| # | Operación | Método y ruta (`/api/v1`) | Bandera | Implementación | Prueba | SHA del incremento |
|---:|---|---|---|---|---|---|
| 1 | `listPublishedRoutesCandidate` | `GET /published-routes` | `Recurring:EnableReads` | `PublishedRoutesController.List` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 2 | `createPublishedRouteCandidate` | `POST /published-routes` | `Recurring:EnableWrites` | `PublishedRoutesController.Create` | `PublicationCreationProductHttpTests` | `b996213` |
| 3 | `listTripInstancesCandidate` | `GET /published-routes/{publishedRouteId}/trips` | `Recurring:EnableReads` | `PublishedRoutesController.Trips` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 4 | `createTripInstanceCandidate` | `POST /published-routes/{publishedRouteId}/trips` | `Recurring:EnableWrites` | `PublishedRoutesController.CreateTrip` | `RecurringWritesProductHttpTests` y `PublicationCreationProductHttpTests` | `de195a6` |
| 5 | `getTripInstanceCandidate` | `GET /trips/{tripInstanceId}` | `Recurring:EnableReads` | `PublishedRoutesController.Trip` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 6 | `updateTripInstanceCandidate` | `PATCH /trips/{tripInstanceId}` | `Recurring:EnableTripEdit` | `RecurringWritesController.Edit` | `RecurringWritesProductHttpTests` | `de195a6` |
| 7 | `createBookingCandidate` | `POST /trips/{tripInstanceId}/bookings` | `Recurring:EnableBookingCreate` | `RecurringWritesController.CreateBooking` | `RecurringWritesProductHttpTests` | `de195a6` |
| 8 | `listDriverTripBookingsCandidate` | `GET /trips/{tripInstanceId}/bookings` | `Recurring:EnableReads` | `PublishedRoutesController.Bookings` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 9 | `listMyBookingsCandidate` | `GET /bookings/me` | `Recurring:EnableReads` | `PublishedRoutesController.MyBookings` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 10 | `cancelBookingCandidate` | `POST /bookings/{bookingId}/cancel` | `Recurring:EnableBookingCancel` | `RecurringWritesController.CancelBooking` | `RecurringWritesProductHttpTests` | `de195a6` |
| 11 | `updatePublishedRouteCandidate` | `PATCH /published-routes/{publishedRouteId}` | `Recurring:EnableWrites` | `PublishedRoutesController.Update` | `PublicationCreationProductHttpTests` | `b996213` |
| 12 | `getPublishedRouteCandidate` | `GET /published-routes/{publishedRouteId}` | `Recurring:EnableReads` | `PublishedRoutesController.Detail` | `PublishedRoutesRuntimeHttpTests` | `b996213` |
| 13 | `cancelTripCandidate` | `POST /trips/{tripInstanceId}/cancel` | `Recurring:EnableTripCancel` | `RecurringWritesController.CancelTrip` | `RecurringWritesProductHttpTests` | `de195a6` |
| 14 | `issueIdempotencyKeyCandidate` | `POST /idempotency/keys` | `Recurring:EnableIdempotencyIssue` | `IdempotencyController.Issue` | `IdempotencyKeysProductHttpTests` | `f3162c3` |

**C08 fuera de las 14 operaciones** (propuestas separadas, no ratificadas, no implementadas en producto):

| ID | Propuesta | Estado | Bloqueo |
|---|---|---|---|
| C08-R1 | Recuperar una credencial emitida o una respuesta perdida dentro de la admisión de 24 h, sin crear una intención nueva | Implementado (candidato, default-off) | Nombres de DTO/estado, custodia/rotación y contrato sin ratificar |
| C08-R2 | Reconciliar un reclamo `UNRESOLVED` o un commit ambiguo; nunca reemitir automáticamente | Implementado (candidato, default-off) | Contrato, autoridad real, revocación concurrente e índice único sin ratificar |

**Conteos:** runtime normal **39** rutas; 14/14 operaciones recurrentes en producto guardado y probadas; C08 **3/3** (emisión, R1 y R2 implementadas como candidatas); habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**. Evidencia vigente de las cinco suites en `test-results/c08-recovery-e01c92f/`: **969/969**, 0 fallidas, 0 omitidas.

## 14. Incremento C08-R1/R2 (`e01c92f`)

Fecha 09/12/2026. Rama `feature/c08-recovery-impl`. Commit `e01c92f` (`feat(idempotency): add C08 credential recovery and durable result query`).

- `GET /idempotency/keys/{intentId}` (R1) reproduce la credencial emitida y su admisión original; `GET /idempotency/operations/{intentId}` (R2) lee el recibo terminal durable. Ambas son de solo lectura, JWT, rate limit `idempotency-recovery` (30/min por `sub`) y banderas independientes por defecto `false`.
- R2 no repite la mutación ni reemite: devuelve `COMPLETED`/`REJECTED` dentro de 7 días o falla cerrada con `IDEMPOTENCY_RESULT_UNRESOLVED`, `IDEMPOTENCY_INTENT_AMBIGUOUS`, `IDEMPOTENCY_CREDENTIAL_UNAVAILABLE` o `IDEMPOTENCY_RESULT_UNAVAILABLE`.
- Evidencia: Architecture 2/2, Contract 9/9, Unit 478/478, Security 26/26, Integration 454/454; total **969/969**, 0 fallidas, 0 omitidas. TRX en `test-results/c08-recovery-e01c92f/`; SHA-256 y comandos en [`docs/candidato-c08-recuperacion-e01c92f.md`](candidato-c08-recuperacion-e01c92f.md).
- El contrato v0.3 declara ambas rutas como `PROPOSED_UNRATIFIED` y `x-default: disabled`. Gate SDD-1 sigue **NO APROBADO**; decisiones abiertas: nombres de DTO/estado, índice único `(account, environment, intentId)`, retención/purga y rotación/custodia del secreto.
- Sin push, merge, despliegue, Azure ni proveedores reales. `opencode.json` se preservó sin commit.

## 15. M-05 reprogramación escalonada (2026-12-12)

DaRa ratificó la opción B para implementación experimental local. No altera Gate SDD-1 ni autoriza Testing conectado/Release. Cambio en rama `codex/backend-m05-reschedule`, con base `9692e300aeeeff0afcc07efaa464e9622a3d9fa2`.

- `Recurring:EnableTripReschedule` es una bandera adicional, default `false`, aplicable únicamente al ciclo PREPARED/RESCHEDULE/ACTIVATE/DISCARD. No bloquea ni sustituye las banderas de operaciones ordinarias: CREATE `SCHEDULED`, EDIT y cancelación ordinaria siguen bajo sus guardas propias. Para comandos de reprogramación siguen siendo necesarias además las guardas de escritura/cancelación y la puerta de ruta correspondiente; ningún ambiente fue configurado para activarla.
- PREPARED crea una salida nueva ligada a original del mismo titular/publicación, owner-only y no reservable. El recibo CREATE conserva el resultado histórico PREPARED para replay aun después de que el reemplazo transicione.
- RESCHEDULE cancela original y reservas activas, conserva el snapshot de condiciones y registra eventos dentro de una transacción MongoDB, con guardas de conductor/vehículos y una clave C08 propia.
- ACTIVATE es una intención separada, requiere la original cancelada con vínculo coincidente, estado PREPARED/version esperada, revalida titular/publicación, usuario, vehículo verificado/capacidad, horizonte/corte/fecha, puntos de recogida y conflictos bajo guardas. Un fallo terminal deja la candidata PREPARED; otra decisión requiere otra clave. La cancelada nunca se reactiva.
- DISCARD solo cambia PREPARED a DISCARDED y nunca compensa la cancelación original. Reservas nuevas son voluntarias; no se transfieren reservas.
- Prueba local: `:Rutitas.UnitTests` **505/505**. `TripCreationProductHttpTests` **6/6**, incluido atomicidad ante evento duplicado sintético, replay histórico, reserva voluntaria, conflictos, discard, bandera apagada y carrera ACTIVATE (una ganadora, otra VERSION_CONFLICT); `RecurringWritesProductHttpTests` **2/2**. Evidencia TRX generada bajo `Rutitas.Api/tests/*/TestResults/`; MongoDB 7 local, replica set desechable en loopback, datos sintéticos. No es evidencia de Testing/Azure ni de despliegue.
- El YAML lista **14 operaciones** del candidato recurrente v0.3 y, por separado, **dos propuestas C08-R1/R2** (16 `operationId` en total). M-05 está implementado y probado únicamente en esta rama local; no está conectado ni desplegado. Otras DEC, SDD-1, conformidad conjunta, CI remota y ejecución conectada siguen pendientes. M-05 no cambia el inventario funcional original ni declara ratificadas otras políticas (caducidad PREPARED, reclamaciones temporales, retención/purga o misma hora frente a índice histórico).
- No se ejecutaron operaciones conectadas, ni push/PR/merge/deploy. No se cambió Azure, U-06 o configuración de flags.
