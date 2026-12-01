# BACKEND-DELETE-001 — Plan de pruebas y evidencias

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

La matriz siguiente conserva los criterios de prueba. No atribuir automáticamente un PASS individual a cada ID por un total xUnit.

| ID | Escenario | Criterio esperado | Tipo de evidencia |
|---|---|---|---|
| DEL-V01 | Solicitud autenticada | Estado pendiente y 202 propuesto; fecha exacta UTC+7 días | HTTP + repositorio |
| DEL-V02 | Sin JWT | 401 sin cambios | HTTP |
| DEL-V03 | Solicitud duplicada | Sin prolongar vencimiento ni crear trabajos duplicados | Integración |
| DEL-V04 | Cuenta pendiente usa JWT anterior | Perfil/rutas/otros recursos denegados | Seguridad |
| DEL-V05 | Credencial `deletion:cancel` en rutas/perfil | Acceso siempre rechazado | Seguridad |
| DEL-V06 | Reautenticación válida e inválida | Solo credencial restringida, rate limit, sin enumeración | HTTP/seguridad |
| DEL-V07 | Cancelar antes de vencimiento | Vuelve a `active`, no ejecuta borrado, revoca credencial de recuperación | Unitarias/integración |
| DEL-V08 | Cancelación en o después del vencimiento | Rechazo con error pactado, sin restaurar | Reloj simulado |
| DEL-V09 | Procesar al vencer | Elimina todos los datos del inventario y conserva terceros | Mongo real Testcontainers |
| DEL-V10 | JWT anterior tras eliminación | 401 | Seguridad |
| DEL-V11 | Falla temporal Mongo | No confirma borrado; recupera con retry | Falla simulada + integración |
| DEL-V12 | Reinicio durante `deleting` | Reanuda desde checkpoint, estado final verificable | Integración |
| DEL-V13 | Cancelación contra worker concurrente | Gana una sola transición atómica | Integración concurrencia |
| DEL-V14 | Dos workers simultáneos | No duplican trabajo destructivo ni comprometen datos ajenos | Integración concurrencia |
| DEL-V15 | Regresión endpoints actuales | Siete endpoints existentes siguen compatibles | Contrato/xUnit + Android |
| DEL-V16 | Retención/respaldos/excepciones | Política autorizada y resultados verificados | Revisión documental + recuperación |

**Reglas de reporte:** registrar hora UTC, SHA/branch, comandos, suite, número real de pruebas y 0/errores/omitidos, tipo de simulación, qué dependencias se usaron y resultados. Un test escrito no cuenta como aprobado. No imprimir contraseñas, hashes, JWTs ni datos reales.

## Pruebas complementarias de seguridad

| ID | Escenario | Resultado esperado |
|---|---|---|
| DEL-V17 | JWT anterior tras cancelar eliminacion | HTTP 401; debe iniciar una sesion nueva |
| DEL-V18 | Reutilizar token de recuperacion consumido | Solicitud rechazada; no modifica el estado |
| DEL-V19 | Cancelar exactamente al vencimiento | Solicitud rechazada; no restaura la cuenta |
| DEL-V20 | Solicitudes simultaneas de eliminacion | Una sola transicion y vencimiento original |
| DEL-V21 | Error durante borrado definitivo | Estado recuperable; nunca marcar deleted antes de verificar |
| DEL-V22 | Token de recuperacion en endpoints normales | HTTP 401 o 403 segun contrato; nunca concede acceso |

## Evidencia ejecutada y límites
[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.
Consultar también `cierre-local-publicacion-2026-11-26.md` y `matriz_conciliacion_local_2026-11-19.md` (cortes históricos). La asignación exhaustiva de evidencias por ID, retención/respaldos y aceptación conjunta permanecen pendientes.
