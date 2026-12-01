# BACKEND-DELETE-001 — Especificación SDD de eliminación programada

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

Fuente inicial: coordinación 18/11/2026; E04. Autorización 01/12/2026: conciliación documental, commit, push y PR, sin despliegue.

## Objetivo y alcance
Permitir al titular autenticado solicitar la eliminación de su cuenta, bloquear su uso normal inmediatamente, permitir recuperación segura solo antes de siete días exactos y ejecutar el borrado definitivo y verificable de los datos personales asociados cuando venza el plazo. La desactivación **no** equivale a la eliminación definitiva. No incluye crear servicios de pago ni modificar los siete endpoints existentes de manera incompatible.

## Requisitos verificables
| ID | Requisito | Criterio de aceptación |
|---|---|---|
| DEL-R01 | Solicitud autenticada | Identidad exclusivamente del JWT validado; sin JWT, HTTP 401; solicitud exitosa registra estado pendiente y fechas UTC en una operación atómica de cambio de estado. |
| DEL-R02 | Plazo exacto | `deleteAfterUtc = requestedAtUtc + TimeSpan.FromDays(7)` desde un `TimeProvider` inyectable; comparaciones UTC. |
| DEL-R03 | Suspensión inmediata | JWTs ordinarios, incluidos tokens anteriores, no permiten perfil, rutas, modificación ni cualquier recurso protegido tras pasar a `pending_deletion`. |
| DEL-R04 | Recuperación restringida | Reautenticación independiente contra credenciales existentes y emisión de credencial temporal de alcances `deletion:read` y `deletion:cancel` exclusivamente; nunca aceptar esa credencial como JWT normal. No devolver credenciales de recuperación en logs. |
| DEL-R05 | Cancelación limitada | Solo antes del vencimiento, si no empezó el borrado irreversible, usando credencial restringida validada; cambio atómico a `active`, invalidación de autorización de recuperación y de sesiones anteriores. |
| DEL-R06 | Duplicados y carreras | Solicitudes repetidas no renuevan la fecha; cancelación versus inicio de eliminación se decide con actualización condicional atómica y versión/estado. |
| DEL-R07 | Ejecución idempotente | Al vencer, procesador recuperable tras reinicio reclama el trabajo; reintentos no duplican efectos ni borran datos ajenos; no depender solo de TTL. |
| DEL-R08 | Borrado integral | Inventario aprobado de cuenta, credenciales, perfiles, fotos/documentos, rutas, reservas, mensajes, incidencias, relaciones y copias personales; borrar/desvincular solamente propiedad del titular. |
| DEL-R09 | Fallas parciales | Registrar progreso mínimo y puntos de reanudación; reconciliar fallas en MongoDB, sin declarar borrado concluido antes de verificar todos los pasos. |
| DEL-R10 | Protección de terceros | Preservar información compartida de otros usuarios y resolver anonimización/desvinculación en datos compartidos. Excepciones legales, respaldo y retención requieren aprobación específica de privacidad. |
| DEL-R11 | Revocación final | Al concluir, credenciales y sesiones antiguas imposibilitan acceso; impedir recuperación/reutilización de cuenta eliminada de manera no autorizada. |
| DEL-R12 | Evidencia y privacidad | Pruebas con datos ficticios, sin JWT/contraseñas/PII en trazas, sin llamadas a nube ni costos; documentar qué datos se eliminaron realmente. |

## Estados de dominio propuestos
`active` → `pending_deletion` → `deleting` → `deleted` (si existe registro mínimo de auditoría permitido). Cancelación: `pending_deletion` → `active` solo si `nowUtc < deleteAfterUtc` y el borrado no ha sido reclamado. `deleting` no puede cancelarse. Los campos y registros de auditoría deben tener una política de datos mínima aprobada.

## Contrato local implementado

Referencia: `contracts/openapi-delete-v04-local.yaml`, sin modificar sus versiones ni autorizaciones históricas. Conformidad técnica de diseño v0.3 documentada; v0.4 es implementación local, no aprobación de despliegue.

| Operación bajo `/api/v1` | Control y resultado local |
|---|---|
| DELETE `/users/me` | JWT ordinario activo; 202 si se confirma solicitud; 503 si no hay admisión segura. |
| GET `/users/me/deletion` | Credencial restringida de recuperación; 200 estado, 410 cuando corresponda a titular acreditado. |
| POST `/auth/deletion/recovery` | Reautenticación elegible; 200 con credencial opaca de 300 s, hash persistido, permisos deletion:read y deletion:cancel. |
| POST `/users/me/deletion/cancel` | Credencial restringida; 200 confirmado antes del vencimiento, consume credencial y exige nuevo login. |

El plazo de siete días corresponde a la recuperación, no es promesa de borrado remoto a los siete días. Los errores, idempotencia de persistencia y reconciliación siguen el YAML. Consultar estado no consume la credencial. El JWT ordinario suspendido no autoriza consultas de recuperación.

## Inventario y privacidad
Consultar `inventario-datos.md` y `propuesta-retencion-privacidad.md`. La eliminación física local no acredita borrado integral de todos los datos, respaldos o recursos compartidos.
## Decisiones abiertas bloqueantes
- Inventario operativo, retención de jobs, datos compartidos, excepciones legales y respaldos/restauración.
- Reconciliación de commits inciertos y trabajos bloqueados; disponibilidad transaccional y TLS productivos.
- 28 escenarios conjuntos Android–Backend NOT_RUN. No aprobar Gate SDD-1 ni habilitar producción.

## Límites de aprobación
[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.
La arquitectura G3 y equivalencia de gates fueron ratificadas en `ratificacion-coordinacion-2026-11-26.md`; ello no equivale a aprobar todos los gates.
