# Informe de respuestas — preguntas del profesor (Backend)

**Proyecto:** Rutitas Backend.
**Fecha:** 08/12/2026.
**SHA evaluado:** `fdab5f08f7a60946700f502f9945850cbc1880a0` (`feature/recurring-writes-product`).
**Base:** `8b466256e7cee7400f6c83becab6566df1490cfd`, rama independiente de `main`.
**Alcance:** solo Backend; sin push, merge, despliegue, proveedores reales ni cambios de infraestructura.

> Este documento responde, punto por punto, las preguntas de Backend planteadas en la sesión. La matriz completa está en [`docs/trazabilidad-recurrentes-v03.md`](trazabilidad-recurrentes-v03.md). No se reproduce aquí texto literal del profesor; se enumera la cobertura para no alterar ni atribuir palabras.

## 1. ¿Cuántas de las 14 operaciones recurrentes quedaron implementadas y acreditadas?

**Respuesta corta:** 8/14 en la ruta de producto (con prueba de comportamiento) y 6/14 solo como laboratorio. **0/14 habilitadas por defecto y 0/14 ratificadas.**

| Métrica | Resultado |
|---|---:|
| Operaciones del contrato v0.3 | 14 |
| Existen en código (producto o laboratorio) | 14/14 |
| En el runtime normal de producto | 8/14 |
| Con prueba de comportamiento de producto | 8/14 |
| Solo laboratorio (`[NonController]`, no registradas) | 6/14 |
| Habilitadas por defecto | 0/14 |
| Publicadas en Azure | 0/14 |
| Ratificadas | 0/14 |

Implementadas en esta entrega: `POST /published-routes` y `PATCH /published-routes/{publishedRouteId}` (commit `fdab5f0`). Las 6 lecturas ya estaban en la base (commit `3bd4f13`, incluidas en `8b46625`). Las 6 restantes existen solo como laboratorio experimental.

**No debe reportarse “14/14 implementadas en producción”.**

## 2. ¿Qué endpoints tienen trazabilidad sobre el inventario del SHA?

La trazabilidad completa está en la sección 2 de la matriz. Resumen:

- **Runtime normal de producto:** 25 endpoints documentados en `BackendHttpInventoryTests.RuntimeOperations`.
- **Recurrentes dentro de ese runtime:** 8 (6 `GET` + 2 escrituras).
- **Solo laboratorio:** 6 operaciones recurrentes, en controladores `[NonController]` que no se registran en runtime normal y solo se inyectan en fábricas de prueba.
- **Publicados en Azure:** 0; no hay evidencia de despliegue en este repositorio.

Cada fila de la matriz indica método, ruta, origen (base/nueva/lab), runtime, guardia, controlador, fecha/commit del contrato, pruebas y resultado. La distinción **base vs nueva vs laboratorio** evita presentar como trabajo de esta entrega lo que ya existía.

## 3. ¿Cuántas pruebas pasaron por suite?

| Suite | Aprobadas / Total | Fallidas | Omitidas |
|---|---:|---:|---:|
| Architecture | 2/2 | 0 | 0 |
| Contract | 9/9 | 0 | 0 |
| Integration | 433/433 | 0 | 0 |
| Security | 26/26 | 0 | 0 |
| Unit | 357/357 | 0 | 0 |
| **Total** | **827/827** | **0** | **0** |

Compilación Release: **0 advertencias, 0 errores**.

TRX conservados con SHA-256 en `test-results/<Suite>/`; hashes en la sección 3.3 de la matriz. Entorno: Windows, .NET `10.0.404`, Docker `25.0.2`, MongoDB `7.0.45`, `2026-12-08`.

**Condición local:** la integración requirió serializar colecciones (`xunit.runner.json` solo en `bin/`, sin commit) porque el host paralelo agotó los 16 GB (`Out of memory`). CI no usa esa mitigación. Los replica sets locales se levantaron igual que en `.github/workflows/ci.yml` (`rs0` en 27018 y `rs000000000001` en 27032).

**Advertencia de honestidad:** el árbol de trabajo tiene cambios locales del usuario no confirmados (`UsersController.cs`, `ApiFlowTests.cs`, `opencode.json`). No se modificaron ni se commitearon. El TRX de 433 casos no incluye la prueba local `ProfileResponseDisallowsCaching` (verificada ausente), por lo que los conteos corresponden al código de `fdab5f0`.

## 4. ¿Qué bloquea las 6 operaciones restantes y qué evidencia se requiere?

| Operación | Requisito/Decisión faltante | Responsable | Evidencia requerida |
|---|---|---|---|
| `CREATE_TRIP` | Autoridad de vehículo/conductor, elegibilidad y procedencia del catálogo | Producto + Seguridad | Spec aprobada y regla de elegibilidad verificable en servidor |
| `UPDATE_TRIP` | Política de ocurrencia, zona horaria, capacidad e histórico | Producto | Regla de ocurrencia y límites de edición aprobados |
| `CANCEL_TRIP` | Efecto sobre reservas activas, saldo y ventana de cancelación | Producto | Política de cancelación/restitución aprobada |
| `CREATE_BOOKING` | Autoridad de capacidad/saldo (C08) y clave de firma emitida por servidor | Producto + Seguridad | Diseño C08 aprobado y gestión de claves |
| `CANCEL_BOOKING` | Restitución única, concurrencia y estados terminales | Producto | Regla de restitución y reconciliación aprobada |
| `POST /idempotency/keys` | Retención, tombstones, recuperación y rotación de claves | Seguridad + Producto | Política de idempotencia y claves aprobada |

Mientras no existan esas decisiones, el código de producto permanece con banderas apagadas y las 6 operaciones no se exponen en runtime normal.

## 5. Azure, TLS, réplicas, balanceo, observabilidad y CD: ¿qué prueba el código y qué debe evidenciar Ulises?

**Este repositorio prueba (local):**
- Registro exacto de rutas de producto y ausencia de las de laboratorio.
- Autenticación JWT, permisos, visibilidad por propietario y códigos de error.
- Validación, idempotencia, replay, conflicto de versión y transacciones en replica set local.
- Persistencia y lecturas en MongoDB local.

**Ulises debe evidenciar (no lo prueba este repositorio):**
- Aprovisionamiento real de Azure y topología de réplica administrada.
- TLS/HSTS, certificados y terminación en el borde.
- Balanceo de carga y health checks reales.
- Logs, métricas, trazas y alertas configuradas y verificadas.
- Pipeline CD, secretos, permisos de despliegue y rollback.
- Respaldos/restauración y control de costo.
- Llamadas a proveedores reales (no se hicieron) y publicación efectiva de endpoints (hoy: 0).

No se declara ninguna capacidad de Azure como implementada.

## 6. Agentes y skills: ¿configurados o realmente usados?

- **Configurados:** 5 subagentes y 5 skills en `.opencode/`, de solo lectura, con `webfetch`, `websearch` y `task` denegados.
- **Usados en esta entrega:** **ninguno**. La implementación y las pruebas se hicieron directamente, sin invocar subagentes ni skills para programar.

## 7. ¿Se puede atribuir algún resultado a Móvil?

No. No hay repositorio móvil en este espacio de trabajo. Cualquier resultado de Móvil es no verificable aquí y no debe atribuirse a este repositorio Backend. Este informe cubre exclusivamente Backend.

## 8. Estado y límites

- El contrato v0.3 es candidato; **Gate SDD-1 NO APROBADO**. La implementación es retrospectiva respecto de un contrato no ratificado.
- No hubo push, merge, despliegue, llamadas a proveedores reales ni cambios de infraestructura.
- No se modificaron ni commitearon los cambios locales del usuario.
- La evidencia es local y reproducible con los comandos y la condición de serialización documentados.
