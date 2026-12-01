# BACKEND-DELETE-001 — Estado vigente

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

## Evidencia verificable
[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.

## Contrato local implementado

Referencia: `contracts/openapi-delete-v04-local.yaml`, sin modificar sus versiones ni autorizaciones históricas. Conformidad técnica de diseño v0.3 documentada; v0.4 es implementación local, no aprobación de despliegue.

| Operación bajo `/api/v1` | Control y resultado local |
|---|---|
| DELETE `/users/me` | JWT ordinario activo; 202 si se confirma solicitud; 503 si no hay admisión segura. |
| GET `/users/me/deletion` | Credencial restringida de recuperación; 200 estado, 410 cuando corresponda a titular acreditado. |
| POST `/auth/deletion/recovery` | Reautenticación elegible; 200 con credencial opaca de 300 s, hash persistido, permisos deletion:read y deletion:cancel. |
| POST `/users/me/deletion/cancel` | Credencial restringida; 200 confirmado antes del vencimiento, consume credencial y exige nuevo login. |

El plazo de siete días corresponde a la recuperación, no es promesa de borrado remoto a los siete días. Los errores, idempotencia de persistencia y reconciliación siguen el YAML. Consultar estado no consume la credencial. El JWT ordinario suspendido no autoriza consultas de recuperación.

## Inventario de código y finalidades (no constatación de datos desplegados)

| Colección | Categorías modeladas | Finalidad técnica | Conservación/eliminación |
|---|---|---|---|
| users | Id, email, nombre visible, teléfono opcional, hash de contraseña, rol, estado, versión de sesión, fechas, hash y expiración de recuperación | Identidad, perfil, autenticación, autorización y recuperación | Eliminación física del titular probada localmente; política productiva y respaldos pendientes. |
| routes | Identificadores, código, nombre, descripción, origen/destino, paradas, distancia/duración, estado/visibilidad, fechas | Catálogo de rutas | Preservar datos compartidos; no asumir propiedad individual; revisar datos personales en textos/ubicaciones. |
| revoked_tokens | Jti y fechas de expiración/revocación | Revocación de sesiones | Verificar expiración efectiva e índices en el entorno real; no asumir anonimización. |
| account_deletion_jobs | Id, UserId, versión de sesión esperada, estado, checkpoint, fechas, lease/fencing, intentos y código de error | Ejecución durable, reconciliación y seguridad | Identificadores vinculables; minimización y plazo definitivo pendientes. No almacena credenciales ni perfil. |

No se acredita almacenamiento efectivo de reservas, viajes, mensajes, incidencias, fotografías o documentos por este inventario. Evaluar otros módulos y almacenamiento externo por separado. No afirmar ausencia de datos personales reales por el uso de datos sintéticos en las pruebas.

## LANDING-FINAL-001 — evidencia operativa pendiente

Corte de repositorio: `9b32a119defcea1b559ee201a178c032142e3415`. Este SHA no acredita el SHA desplegado.

| Comprobación | Estado | Evidencia requerida (solo lectura, sin PII ni secretos) |
|---|---|---|
| SHA Azure y entorno efectivo | NO VERIFICADO | Registro de despliegue exitoso correlacionado con commit/artefacto y aplicación/slot activos. |
| Operaciones realmente disponibles | NO VERIFICADO | Inventario de rutas del artefacto desplegado, configuración efectiva y evidencia autorizada no mutante. No probar DELETE, login, registro ni cancelación en producción. |
| Tratamiento de datos personales reales | NO VERIFICADO | Inventario de colecciones, metadatos/conteos agregados y confirmación del custodio sobre origen de datos; no consultar documentos individuales. |
| Categorías y finalidades efectivas | NO VERIFICADO | Contrastar inventario de código con esquema, servicios y flujos efectivos, sin extraer valores. |
| Regiones Azure y Atlas | NO VERIFICADO | Ubicación efectiva de aplicación, datos, réplicas y respaldos cuando existan. |
| Retención, respaldos y eliminación | PENDIENTE | Configuración efectiva de backups/TTL/restauración y política ratificada; no equiparar plazo de recuperación con plazo de purga. |
| Worker DELETE-001 | Código: off por defecto y Testing exclusivo; runtime NO VERIFICADO | Entorno efectivo, valor booleano Enabled y evidencia de registro/estado, sin volcar configuración completa. |

Responsables: Mark concilia repositorio; Ulises acredita infraestructura en lectura; coordinación ratifica aviso. Mantener eliminación remota anunciada como NO OPERATIVA hasta evidencia suficiente. No afirmar que Azure/Atlas carecen de datos reales. Sin cambios de infraestructura, datos reales, despliegues o gasto adicional ($0 MXN). Gate SDD-1 NO APROBADO.

## Referencias SDD
`specs/014-backend-delete-001/`: especificación, plan, tareas, pruebas, trazabilidad, inventario y propuesta de retención. Conservar informes fechados como registros históricos.
