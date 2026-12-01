# BACKEND-DELETE-001 — Inventario de datos

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

## Inventario de código y finalidades (no constatación de datos desplegados)

| Colección | Categorías modeladas | Finalidad técnica | Conservación/eliminación |
|---|---|---|---|
| users | Id, email, nombre visible, teléfono opcional, hash de contraseña, rol, estado, versión de sesión, fechas, hash y expiración de recuperación | Identidad, perfil, autenticación, autorización y recuperación | Eliminación física del titular probada localmente; política productiva y respaldos pendientes. |
| routes | Identificadores, código, nombre, descripción, origen/destino, paradas, distancia/duración, estado/visibilidad, fechas | Catálogo de rutas | Preservar datos compartidos; no asumir propiedad individual; revisar datos personales en textos/ubicaciones. |
| revoked_tokens | Jti y fechas de expiración/revocación | Revocación de sesiones | Verificar expiración efectiva e índices en el entorno real; no asumir anonimización. |
| account_deletion_jobs | Id, UserId, versión de sesión esperada, estado, checkpoint, fechas, lease/fencing, intentos y código de error | Ejecución durable, reconciliación y seguridad | Identificadores vinculables; minimización y plazo definitivo pendientes. No almacena credenciales ni perfil. |

No se acredita almacenamiento efectivo de reservas, viajes, mensajes, incidencias, fotografías o documentos por este inventario. Evaluar otros módulos y almacenamiento externo por separado. No afirmar ausencia de datos personales reales por el uso de datos sintéticos en las pruebas.

## Pendientes
Ver `propuesta-retencion-privacidad.md` y `docs/BACKEND_DELETE_001.md`. No se ha realizado inspección de datos reales ni cambiado infraestructura en esta conciliación.
