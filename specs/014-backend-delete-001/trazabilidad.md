# Matriz de trazabilidad — BACKEND-DELETE-001

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

Los vínculos requisito/tarea/prueba se conservan; la última columna describe alcance documentado, no aceptación individual.

| Requisito | Plan/tarea | Prueba | Evidencia actual |
|---|---|---|---|
| DEL-R01, R02 | DEL-T04, T05 | DEL-V01, V02, V03 | Solicitud/UTC: evidencia local |
| DEL-R03 | DEL-T04, T09 | DEL-V04, V15 | Suspensión: evidencia local; alcance integral pendiente |
| DEL-R04 | DEL-T02, T06 | DEL-V05, V06 | Recuperación restringida: evidencia local |
| DEL-R05, R06 | DEL-T05, T06 | DEL-V07, V08, V13 | Cancelación/concurrencia: evidencia local |
| DEL-R07 | DEL-T07 | DEL-V11, V12, V14 | Worker durable: evidencia local; recuperación incierta pendiente |
| DEL-R08, R10 | DEL-T03, T08 | DEL-V09, V16 | Borrado sintético parcial; inventario/retención pendientes |
| DEL-R09 | DEL-T07, T08 | DEL-V11, V12 | Checkpoints/reintentos: evidencia local; recuperación incierta pendiente |
| DEL-R11 | DEL-T04, T08 | DEL-V10 | Revocación y borrado sintético: evidencia local |
| DEL-R12 | DEL-T09, T10 | DEL-V15, V16 | Regresión local; privacidad/Android pendientes |

[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.
Los 72 casos históricos de Fase A no son evidencia exclusiva de DELETE-001.
## Cobertura adicional propuesta

| Requisito | Tarea | Prueba complementaria |
|---|---|---|
| DEL-R03, DEL-R05, DEL-R11 | DEL-T04, DEL-T06 | DEL-V17 |
| DEL-R04, DEL-R05 | DEL-T06 | DEL-V18 |
| DEL-R02, DEL-R05 | DEL-T05, DEL-T06 | DEL-V19 |
| DEL-R06 | DEL-T05 | DEL-V20 |
| DEL-R07, DEL-R09 | DEL-T07, DEL-T08 | DEL-V21 |
| DEL-R03, DEL-R04 | DEL-T04, DEL-T06, DEL-T09 | DEL-V22 |

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.
