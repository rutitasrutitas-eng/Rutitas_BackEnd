# Spec candidata 018 — Registro y selector de vehículos del conductor

**Proyecto:** Rutitas Backend (este repositorio).
**Fecha:** 08/12/2026.
**Rama:** `feature/recurring-writes-vehicles`.
**Commit de código y pruebas:** `1fb8ac8`.
**Estado:** decisión=`propuesto`; ejecución=`implementado` (local); verificación=`aprobada` (local, 886/886); tipo=`experimental`; Gate SDD-1 **NO APROBADO**.
**Autoridad humana citada:** instrucción de Mark del 08/12/2026 para implementar con autoridad de servidor y preservar reservas aceptadas. En Testing, Ulises es el acreditador autorizado de titularidad, elegibilidad y asientos. Esta spec **no** ratifica el flujo documental de `005-conductores-documentos`.

> Documento candidato. No declara el flujo aprobado, habilitado por defecto, desplegado en Azure ni consumido desde Android.

## 1. Objetivo

Permitir que un conductor autenticado registre sus vehículos, consulte únicamente los suyos y obtenga una lista de vehículos elegibles que Ame pueda usar como selector antes de crear un viaje. La acreditación de titularidad y asientos es una operación administrativa separada; el conductor nunca puede autoatribuirse estado `verified` ni asientos habilitados.

## 2. Alcance

- Alta de vehículo por el propietario autenticado.
- Edición versionada de datos declarados mientras el vehículo está `pending_review` o `rejected`.
- Revocación por el propietario, con pérdida inmediata de elegibilidad.
- Selector `GET /api/v1/vehicles/me?scope=eligible|all` con proyección pública mínima.
- Listado administrativo y acreditación versionada por un revisor con rol `admin`.
- Persistencia en MongoDB (`vehicles`) como fuente autoritativa para la creación de viajes.

## 3. Exclusiones

- Carga, revisión o almacenamiento de documentos de identidad, licencia o tarjeta de circulación.
- Verificación de antecedentes, elegibilidad del conductor o vigencia legal del vehículo.
- Flujo de apelación, notificaciones, historial de revisiones o auditoría externa.
- Contratos móviles, pantallas, accesibilidad o publicación en Play.
- Reprogramación de viajes y transferencia de reservas.

## 4. Estados del vehículo

| Estado | Significado | ¿Elegible para viajes? |
|---|---|---|
| `pending_review` | Registrado por el conductor, sin acreditar | No |
| `verified` | Acreditado por un revisor autorizado | Sí, si los asientos y campos son válidos |
| `rejected` | Revisado y rechazado; el dueño puede corregir | No |
| `inactive` | Revocado por el dueño o dado de baja | No |

Transiciones permitidas (candidatas):

- `pending_review → verified | rejected`
- `rejected → verified | rejected` (corrección y nueva revisión)
- `verified → verified | inactive`
- `pending_review | rejected | verified → inactive` (revocación del dueño)
- `inactive` es terminal: no vuelve a `verified` por esta API.

## 5. Reglas

- `ownerUserId` proviene exclusivamente del claim `sub` del JWT validado; nunca del cuerpo.
- El conductor solo envía `make`, `model`, `color` y `declaredPassengerSeats` al registrar.
- `make` 1..80, `model` 1..80, `color` 1..60, recortados; `declaredPassengerSeats` 1..4.
- `enabledPassengerSeats` solo lo fija la acreditación y debe cumplir 1..4 y ser ≤ `declaredPassengerSeats`.
- Edición y acreditación usan `expectedVersion`; una versión obsoleta devuelve `409 VERSION_CONFLICT`.
- El dueño solo edita `pending_review` o `rejected`; un vehículo `verified` debe revocarse o corregirse por el revisor.
- Revocación repetida es idempotente y devuelve el estado `inactive` actual.
- Un vehículo ajeno se comporta como inexistente (`404 NOT_FOUND`) para no filtrar existencia.
- La creación de viajes vuelve a resolver propietario, estado y asientos en el servidor; el `vehicleId` del selector no basta si el vehículo fue revocado.
- JSON estricto: sin miembros duplicados, desconocidos, nulos explícitos ni tipos incorrectos; cuerpo máximo 64 KiB.
- Todas las respuestas llevan `Cache-Control: no-store`.

## 6. Operaciones

| Operación | Método y ruta | Guardia | Autorización |
|---|---|---|---|
| Listar mis vehículos | `GET /api/v1/vehicles/me?scope=eligible\|all` | `Vehicles:EnableReads` | JWT activo |
| Registrar vehículo | `POST /api/v1/vehicles` | `Vehicles:EnableWrites` | JWT activo |
| Editar vehículo | `PATCH /api/v1/vehicles/{vehicleId}` | `Vehicles:EnableWrites` | Dueño |
| Revocar vehículo | `DELETE /api/v1/vehicles/{vehicleId}` | `Vehicles:EnableWrites` | Dueño |
| Listar para revisión | `GET /api/v1/admin/vehicles` | `Vehicles:EnableAccreditation` | Rol `admin` |
| Acreditar vehículo | `PATCH /api/v1/admin/vehicles/{vehicleId}/accreditation` | `Vehicles:EnableAccreditation` | Rol `admin` |

Las tres banderas son independientes y por defecto `false`. Con la bandera apagada la ruta responde `404 NOT_FOUND` para no revelar su existencia.

## 7. Errores

| Código HTTP | `code` | Cuándo |
|---|---|---|
| 400 | `INVALID_REQUEST` | JSON, query, tipo de contenido, límites o identificador inválidos |
| 400 | `INVALID_SEATS` | Asientos habilitados fuera de rango o mayores a los declarados |
| 400 | `LIMIT_EXCEEDED` | Cuerpo mayor a 64 KiB |
| 401 | `UNAUTHENTICATED` | Sin JWT válido o cuenta no activa |
| 403 | `FORBIDDEN` | Cuenta sin rol `admin` en la superficie administrativa |
| 404 | `NOT_FOUND` | Bandera apagada, vehículo inexistente o de otro dueño |
| 409 | `VERSION_CONFLICT` | `expectedVersion` obsoleta |
| 409 | `VEHICLE_NOT_EDITABLE` | Transición de estado no permitida |
| 409 | `VEHICLE_NOT_ELIGIBLE` | La creación de viaje no puede usar el vehículo (propietario, estado, asientos o capacidad) |

## 8. Criterios de aceptación documental

1. El registro devuelve `201` con `status=pending_review`, `enabledPassengerSeats=0` y `version=1`.
2. Un cuerpo con `status` o `enabledPassengerSeats` es rechazado con `400 INVALID_REQUEST`.
3. `scope=eligible` solo lista vehículos propios `verified`; una lista vacía es válida.
4. La acreditación por el rol `admin` fija `enabledPassengerSeats` y `verified`.
5. Un conductor no puede llamar a la acreditación (`403 FORBIDDEN`).
6. Editar con versión obsoleta devuelve `409 VERSION_CONFLICT`.
7. Un vehículo ajeno no se puede leer, editar ni revocar (`404`).
8. Tras la revocación, `scope=eligible` queda vacío y una nueva creación de viaje devuelve `409 VEHICLE_NOT_ELIGIBLE`.
9. Con las banderas apagadas, las seis rutas responden `404`.
10. El inventario de runtime documenta exactamente las seis rutas.

## 9. Evidencia local

Ver [`docs/candidato-vehiculos-1fb8ac8.md`](../../docs/candidato-vehiculos-1fb8ac8.md): Architecture 2/2, Contract 9/9, Unit 408/408, Security 26/26, Integration 441/441; total **886/886**.

## 10. Decisiones abiertas

- Aprobación del flujo documental de `005-conductores-documentos` y de la autoridad de acreditación fuera de Testing.
- Requisitos de documentos, vigencia y apelación.
- Retención y eliminación de datos del vehículo.
- Aprobación del contrato v0.3 y del Gate SDD-1.
