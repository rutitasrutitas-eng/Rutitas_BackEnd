# BACKEND-DELETE-001 — Tareas SDD

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

| ID | Entregable/actividad | Dependencia | Comprobación prevista |
|---|---|---|---|
| DEL-T01 | Confirmar Constitución, AGENTS, decisión autorizada y referencia E04 | Autorización del líder | Revisión SDD y trazabilidad |
| DEL-T02 | Cerrar contrato con Ame: operaciones, códigos, DTO, recuperación | T01 | Aceptación Backend/Móvil documentada |
| DEL-T03 | Inventariar datos personales y recursos compartidos + política de respaldos/excepciones | T01, privacidad | Matriz de cada campo/colección y destino |
| DEL-T04 | Modelar estados, versionado, reloj inyectado y autorización de dos clases de token | T02 | Pruebas de transición y seguridad |
| DEL-T05 | Repositorio Mongo y solicitud atómica con plazo exacto | T03, T04 | Unitarias e integración duplicados/UTC |
| DEL-T06 | Reautenticación, token restringido y cancelación atómica | T02, T04, T05 | 401/409/410; token restringido no accede a rutas |
| DEL-T07 | Worker durable idempotente y reanudación en reinicio | T03, T05 | Reintentos, reinicio, condiciones de carrera |
| DEL-T08 | Borrado por inventario con aislamiento entre titulares | T03, T07 | Ausencia comprobada de datos personales propios y preservación de otros |
| DEL-T09 | Integrar API/OpenAPI y mantener 7 operaciones previas compatibles | T02, T04–T08 | Pruebas de contrato y regresión |
| DEL-T10 | Evidencia técnica, informe, riesgos y memoria/trazabilidad | T01–T09 | `BACKEND_DELETE_001.md` con resultados ejecutados reales |

## Estado de actividades al corte
- T01: autorización y trazabilidad inicial documentadas; no equivale a ratificación global de SDD.
- T02: contrato local v0.4 y conformidad técnica de diseño; aceptación conjunta pendiente.
- T03: inventario de código disponible; inventario real, retención y respaldos pendientes.
- T04–T06: implementación integrada y verificación local de transiciones, recuperación y seguridad.
- T07: worker durable implementado y probado localmente; no habilitado por defecto ni aprobado para producción.
- T08: eliminación física del titular probada con datos sintéticos; borrado integral y recursos compartidos pendientes.
- T09–T10: API y evidencia local/CI disponibles; aceptación Android y privacidad pendientes.

[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.
No se asigna PASS a escenarios oficiales no ejecutados.
