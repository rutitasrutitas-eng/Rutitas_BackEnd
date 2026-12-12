# Candidato de registro y selector de vehículos

**Proyecto:** Rutitas Backend (este repositorio).
**Fecha:** 08/12/2026.
**Rama:** `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`) e independiente de `main`.
**Commit de código y pruebas:** `1fb8ac8` — `feat(vehicles): add driver registry, eligible selector and authorized accreditation`.
**Estado:** implementación y pruebas locales; sin push, sin merge, sin despliegue. El contrato v0.3 y esta superficie siguen candidatos y el **Gate SDD-1 permanece NO APROBADO**.

> Este documento demuestra qué código existe y qué se probó localmente. No declara el flujo ratificado, habilitado por defecto, desplegado en Azure ni acreditado desde Android.

## 1. Alcance del incremento

Seis operaciones nuevas en el runtime normal:

| Operación | Método y ruta | Bandera |
|---|---|---|
| Selector del conductor | `GET /api/v1/vehicles/me?scope=eligible\|all` | `Vehicles:EnableReads` |
| Registro | `POST /api/v1/vehicles` | `Vehicles:EnableWrites` |
| Edición | `PATCH /api/v1/vehicles/{vehicleId}` | `Vehicles:EnableWrites` |
| Revocación | `DELETE /api/v1/vehicles/{vehicleId}` | `Vehicles:EnableWrites` |
| Listado administrativo | `GET /api/v1/admin/vehicles` | `Vehicles:EnableAccreditation` |
| Acreditación | `PATCH /api/v1/admin/vehicles/{vehicleId}/accreditation` | `Vehicles:EnableAccreditation` |

Las tres banderas son independientes y por defecto `false`. Con la bandera apagada la ruta responde `404 NOT_FOUND`; sin JWT responde `401`; la superficie administrativa exige además rol `admin` en el claim y en la cuenta persistida.

## 2. Autoridad y decisiones respetadas

- El propietario se toma del claim `sub` del JWT; el cuerpo no puede enviar `ownerUserId`.
- El conductor solo declara `make`, `model`, `color` y `declaredPassengerSeats` (1..4).
- `status`, `enabledPassengerSeats`, revisor y notas de revisión solo los fija la acreditación administrativa.
- En Testing el acreditador es Ulises con una cuenta `admin` aprovisionada fuera del registro público; el registro nunca crea administradores.
- La creación de viajes sigue resolviendo en servidor propietario, `status=verified` y asientos; tras revocar, una nueva programación devuelve `409 VEHICLE_NOT_ELIGIBLE`.
- El flujo documental de `005-conductores-documentos` (documentos, licencia, antecedentes) **no** se implementó ni se declara aprobado.

## 3. Qué se agregó

| Archivo | Responsabilidad |
|---|---|
| `Rutitas.Domain/Vehicles/VehicleEligibility.cs` | Estados, reglas de registro/acreditación y regla pura de elegibilidad |
| `Rutitas.Application/Vehicles/VehicleContracts.cs` | DTOs y parser estricto de las tres peticiones |
| `Rutitas.Application/Interfaces/IVehicleEligibilityAuthority.cs` | Puertos de elegibilidad y registro (`IVehicleRegistry`) |
| `Rutitas.Infrastructure/Repositories/MongoVehicleEligibilityAuthority.cs` | Adaptador de lectura y escritura sobre `vehicles`, con versión y transiciones |
| `Rutitas.Api/Controllers/VehiclesController.cs` | Registro, edición, revocación y selector |
| `Rutitas.Api/Controllers/AdminVehiclesController.cs` | Listado y acreditación con rol `admin` |
| `Rutitas.Api/Program.cs` | Registro de dependencias (una sola instancia para lectura y escritura) |
| `tests/Rutitas.UnitTests/VehicleRegistryRulesTests.cs` | 36 casos de estados, límites y parsers estrictos |
| `tests/Rutitas.IntegrationTests/VehicleRegistryProductHttpTests.cs` | Flujo HTTP completo y banderas/rol cerrados por defecto |
| `tests/Rutitas.IntegrationTests/TestApiFactory.cs` | Seam de prueba para simular la cuenta administrativa |

Inventario: el runtime normal pasa de 26 a **32** rutas registradas. Documento candidato en [`specs/018-vehiculos-conductor/`](../specs/018-vehiculos-conductor/spec.md) y contrato en [`openapi-vehiculos-candidate.yaml`](../specs/018-vehiculos-conductor/openapi-vehiculos-candidate.yaml).

## 4. Evidencia local (SHA `1fb8ac8`)

Compilación: `dotnet build Rutitas.Api/Rutitas.Api.slnx -c Release` — 0 advertencias, 0 errores.

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Rutitas.ArchitectureTests | 2 | 2 | 0 | 0 | `866D28FA8EFF5A03CA8A6457A96B5538CEC9D633A2BE477780B3DE711209DE38` |
| Rutitas.ContractTests | 9 | 9 | 0 | 0 | `A87CBC7A9901686276214E6F24A0C96E9BB5FB080817FADA1674821ADD3D8EE9` |
| Rutitas.UnitTests | 408 | 408 | 0 | 0 | `AAE40594F4AEA1DD9F5CD4B5B42D0745785314B90E139EA0526A1973ABE31EE4` |
| Rutitas.SecurityTests | 26 | 26 | 0 | 0 | `D0AEFF8AC26846E8FB65C437123D07A23F5F5DF9C1654E45D998A79513B8F779` |
| Rutitas.IntegrationTests | 441 | 441 | 0 | 0 | `6AE67B2471F03DF4F586D66D916AD83E8B7352BE32BC163AAF5EFF426B736AC5` |
| **Total** | **886** | **886** | **0** | **0** | — |

TRX en `test-results/vehiculos-1fb8ac8/`. Entorno: Windows, .NET SDK `10.0.404`, MongoDB local `7.0`, replica sets `rs0` (27018) y `rs000000000001` (27032). La integración usa la mitigación local ya documentada de serialización por memoria en `bin/Release/net10.0/xunit.runner.json`, sin commit.

### 4.1 Casos nuevos de integración

`VehicleRegistryProductHttpTests.SelectorFeedsTripCreationAndRevocationBlocksNewSchedules` demuestra:

1. El cuerpo con `status`/`enabledPassengerSeats` se rechaza con `400 INVALID_REQUEST` (no hay autoatribución).
2. Registro `201`: `pending_review`, `enabledPassengerSeats=0`, `version=1`, `no-store`.
3. `scope=eligible` vacío mientras está pendiente; `scope=all` devuelve el vehículo propio.
4. Edición versionada `200` y conflicto `409 VERSION_CONFLICT` con versión obsoleta.
5. La acreditación por el conductor devuelve `403 FORBIDDEN`.
6. El listado administrativo muestra el vehículo pendiente con su propietario.
7. La acreditación `admin` fija `verified`, 3 asientos y `version=3`.
8. El selector `eligible` devuelve exactamente `vehicleId`, `make`, `model`, `color`, `enabledPassengerSeats`.
9. El `vehicleId` del selector crea un viaje `201` con vehículo del servidor.
10. La revocación deja `inactive` y `version=4`; el selector queda vacío.
11. Una nueva programación devuelve `409 VEHICLE_NOT_ELIGIBLE`.
12. Otro dueño no lee, edita ni revoca (`404`).
13. Un vehículo inactivo no se reacredita (`409 VEHICLE_NOT_EDITABLE`).
14. `scope` inválido o query desconocida devuelve `400`.

`VehicleRegistryProductHttpTests.RegistryFlagsAndRoleStayClosedByDefault` demuestra:

1. Con todo apagado, las seis rutas responden `404`.
2. Con solo `Vehicles:EnableAccreditation=true`, una cuenta sin rol recibe `403 FORBIDDEN` en listado y acreditación.

## 5. Separación de estados

| Dimensión | Estado |
|---|---|
| Implementado en código local | Sí, commit `1fb8ac8` |
| Probado localmente | Sí, 886/886 |
| Disponible en Azure | **No**; esta rama no se desplegó y las banderas siguen apagadas |
| Acreditado desde Android | **No**; no hay repositorio móvil en este espacio |
| Ratificado por autoridad humana | **No**; Gate SDD-1 NO APROBADO |

## 6. Decisiones y bloqueos que permanecen abiertos

- Flujo documental de `005-conductores-documentos`: documentos, vigencia, antecedentes, apelación y autoridad de acreditación fuera de Testing.
- Retención y eliminación de datos del vehículo.
- Las cinco escrituras recurrentes restantes y la emisión de claves de idempotencia (C08).
- Protocolo de reprogramación y transferencia de reservas.
- URL pública HTTPS de Azure Testing; bundle `Rutitas_6567172_AzureTesting.bundle` ausente del espacio de trabajo.
- Validación remota autenticada con Ulises; el gateway de Testing bloquea `GET /api/v1/users/me`.
- Matriz maestra de 37 operaciones pendiente de la reconciliación de Byron.

## 7. Límites

- Evidencia local, no de CI por SHA ni de Azure.
- El contrato v0.3 y este contrato de vehículos no están ratificados; la implementación es retrospectiva.
- Los datos de prueba son sintéticos; no se usaron documentos ni personas reales.
- No hubo push, merge, despliegue, llamadas a proveedores reales ni cambios de infraestructura.
- No se modificó ni commiteó `opencode.json`.
