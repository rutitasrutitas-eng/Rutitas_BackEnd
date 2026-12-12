# Informe de respuestas — preguntas del profesor (Backend)

**Proyecto:** Rutitas Backend.
**Fecha:** 08/12/2026.
**SHA evaluado:** `fdab5f08f7a60946700f502f9945850cbc1880a0` (`feature/recurring-writes-product`).
**Candidato de siete lecturas:** `dff12a4f7e30b7f000a74a01316f97d6a9c95551`, comparado contra la base `8b466256e7cee7400f6c83becab6566df1490cfd`.
**Base:** `8b466256e7cee7400f6c83becab6566df1490cfd`, rama independiente de `main`.
**Alcance:** solo Backend; sin push, merge, despliegue, proveedores reales ni cambios de infraestructura.

> Este documento responde, punto por punto, las preguntas de Backend planteadas en la sesión. La matriz completa está en [`docs/trazabilidad-recurrentes-v03.md`](trazabilidad-recurrentes-v03.md) y la evidencia del lote de lecturas en [`docs/candidato-siete-lecturas-dff12a4.md`](candidato-siete-lecturas-dff12a4.md). No se reproduce aquí texto literal del profesor; se enumera la cobertura para no alterar ni atribuir palabras.

> **Actualización posterior (08/12/2026):** el estado vigente es `f3162c3` (base de lectura `fdab5f0`). Los apartados 1–8 describen el SHA `fdab5f0`; después se sumaron los incrementos `70038f1`, `1fb8ac8`, `de195a6` y `f3162c3`. Conteo vigente: **14/14 operaciones recurrentes en el runtime normal de producto y probadas**, **37 endpoints** en el runtime normal, **1/3 de C08** (emisión; las dos propuestas de recuperación/reconciliación siguen separadas y no ratificadas), **0 habilitadas por defecto**, **0 ratificadas** y **0 desplegadas en Azure con estas rutas**. Evidencia en las secciones 9–12 de la matriz y en [`docs/candidato-escrituras-recurrentes-de195a6.md`](candidato-escrituras-recurrentes-de195a6.md) y [`docs/candidato-c08-f3162c3.md`](candidato-c08-f3162c3.md).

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
| Publicadas y habilitadas en Azure | 0/14 (la revisión base `8b46625` está desplegada según Uli, con banderas apagadas) |
| Ratificadas | 0/14 |

Implementadas en esta entrega: `POST /published-routes` y `PATCH /published-routes/{publishedRouteId}` (commit `fdab5f0`). Las 6 lecturas ya estaban en la base (commit `3bd4f13`, incluidas en `8b46625`). Las 6 restantes existen solo como laboratorio experimental.

**No debe reportarse “14/14 implementadas en producción”.**

## 2. ¿Qué endpoints tienen trazabilidad sobre el inventario del SHA?

La trazabilidad completa está en la sección 2 de la matriz. Resumen:

- **Runtime normal de producto:** 25 endpoints documentados en `BackendHttpInventoryTests.RuntimeOperations`.
- **Recurrentes dentro de ese runtime:** 8 (6 `GET` + 2 escrituras).
- **Solo laboratorio:** 6 operaciones recurrentes, en controladores `[NonController]` que no se registran en runtime normal y solo se inyectan en fábricas de prueba.
- **Desplegados en Azure:** `8b46625` según reporte de Uli (Azure Container Apps, revisión saludable previa al último cambio de escalado, mínimo 0 / máximo 1 réplica). Recurrentes habilitados: 0; `dff12a4f` no está desplegado. No verificado desde este repositorio.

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

**Advertencia de honestidad:** los conteos de 827/827 corresponden a `fdab5f0`; el candidato `dff12a4f` añade el correctivo no-store y los casos de `ApiFlowTests`, por lo que la regresión completa del candidato sigue pendiente y no se reutilizan esos TRX como evidencia de `dff12a4f`. El único cambio local no confirmado es `opencode.json`; no se modificó ni se commiteó.

## 3.1 Lote de siete lecturas: SHA, diff y evidencia (ampliación 08/12/2026)

| Elemento | Resultado |
|---|---|
| Base desplegada | `8b466256e7cee7400f6c83becab6566df1490cfd` |
| Candidato propuesto | `dff12a4f7e30b7f000a74a01316f97d6a9c95551` |
| Correctivo atómico no-store | `dff12a4`: 2 archivos, 50 inserciones |
| Diff `8b46625..dff12a4` | 12 archivos, 1166 inserciones, 33 eliminaciones |
| `ApiFlowTests` (no-store y sesión) | 8/8, 0 fallidas, 0 omitidas |
| `PublishedRoutesRuntimeHttpTests` (siete lecturas y banderas) | 3/3, 0 fallidas, 0 omitidas |
| `WritesStayDisabledUnlessTheRuntimeOptsIn` | 1/1 |
| Total focalizado | 12/12 |
| Regresión completa del candidato | **Pendiente** |

**Composición:** el candidato incluye el correctivo no-store (`Program.cs` + `ApiFlowTests`) y las escrituras de publicación ya incorporadas en `fdab5f0`, que permanecen apagadas por defecto. Si se requiere un candidato sin código de escrituras, debe aplicarse solo `dff12a4` sobre `8b46625`.

**Evidencia HTTP de bloqueo:** con JWT, `POST` y `PATCH` de publicaciones devuelven `404` mientras `Recurring:EnableWrites=false`; `POST` a rutas de salidas/reservas devuelve `405` porque las escrituras de laboratorio no están registradas; la cancelación devuelve `404`. Sin JWT, todas devuelven `401`. Detalle y hashes de TRX en [`docs/candidato-siete-lecturas-dff12a4.md`](candidato-siete-lecturas-dff12a4.md).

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

### 5.1 Infraestructura confirmada por Uli (reporte humano del 08/12/2026)

- `8b46625` está desplegado en **Azure Container Apps**.
- La revisión estaba **saludable** al acreditarse, **antes del último cambio de escalado**.
- Configuración actual: **mínimo 0 réplicas, máximo 1 réplica**.

Alcance de esa confirmación: es un reporte de infraestructura aportado por el responsable, no una verificación independiente desde este repositorio. La revisión desplegada es `8b46625`, **no** el candidato `dff12a4f`; por tanto, el correctivo no-store y las escrituras de publicación del candidato **no están desplegados**. No hay evidencia de que `Recurring:EnableReads` o `Recurring:EnableWrites` estén encendidas en Azure; el valor por defecto del repositorio es `false`.

**Este repositorio prueba (local):**
- Registro exacto de rutas de producto y ausencia de las de laboratorio.
- Autenticación JWT, permisos, visibilidad por propietario y códigos de error.
- Validación, idempotencia, replay, conflicto de versión y transacciones en replica set local.
- Persistencia y lecturas en MongoDB local.
- Correctivo no-store del perfil: `ApiFlowTests` 8/8; siete lecturas y bloqueo de mutaciones: `PublishedRoutesRuntimeHttpTests` 3/3 y `WritesStayDisabled` 1/1.

**Uli debe evidenciar (no lo prueba este repositorio):**
- Verificación posterior al último cambio de escalado (la revisión saludable acreditada es previa a ese cambio).
- Topología de réplica administrada y persistencia real.
- TLS/HSTS, certificados y terminación en el borde.
- Balanceo de carga y health checks reales.
- Logs, métricas, trazas y alertas configuradas y verificadas.
- Pipeline CD, secretos, permisos de despliegue y rollback.
- Respaldos/restauración y control de costo.
- Llamadas a proveedores reales (no se hicieron) y publicación efectiva de los endpoints recurrentes.

No se declara TLS, observabilidad, balanceo, respaldo, rollback ni publicación efectiva de los endpoints recurrentes como verificados.

## 6. Agentes y skills: ¿configurados o realmente usados?

- **Configurados:** 5 subagentes y 5 skills en `.opencode/`, de solo lectura, con `webfetch`, `websearch` y `task` denegados.
- **Usados en esta entrega:** **ninguno**. La implementación y las pruebas se hicieron directamente, sin invocar subagentes ni skills para programar.

## 7. ¿Se puede atribuir algún resultado a Móvil?

No. No hay repositorio móvil en este espacio de trabajo. Cualquier resultado de Móvil es no verificable aquí y no debe atribuirse a este repositorio Backend. Este informe cubre exclusivamente Backend.

## 8. Estado y límites

- El contrato v0.3 es candidato; **Gate SDD-1 NO APROBADO**. La implementación es retrospectiva respecto de un contrato no ratificado.
- No hubo push, merge ni llamadas a proveedores reales desde este repositorio; no se realizaron cambios de infraestructura. El despliegue de `8b46625` en Azure es un reporte de Uli, no una acción de este repositorio.
- No se modificó ni commiteó `opencode.json`; los demás cambios locales quedaron en commits de la rama.
- La regresión e integración completas del candidato `dff12a4f` siguen pendientes; los 12/12 focalizados no las sustituyen.
- La evidencia es local y reproducible con los comandos y la condición de serialización documentados.

## 9. Ampliación: escritura de viajes con autoridad de vehículo (`70038f1`)

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`). Este apartado amplía el informe; no cambia lo dicho sobre `dff12a4f`.

- **Implementado:** `POST /api/v1/published-routes/{publishedRouteId}/trips` en el runtime de producto, apagado por defecto con `Recurring:EnableWrites=false` (responde `404`) y autenticado con JWT (`401` sin credencial).
- **Fuente del vehículo:** colección `vehicles` en servidor. El cliente solo envía `vehicleId`; el servidor exige propietario, `status=verified`, asientos 1..4 y capacidad no mayor a los asientos habilitados. No se aceptan datos de vehículo declarados por el cliente.
- **Respeto a decisiones abiertas:** el registro/revisión de vehículos de `005-conductores-documentos`, la elegibilidad del conductor y el protocolo de reprogramación siguen pendientes; `mode` distinto de `SCHEDULED` devuelve `409 RESCHEDULE_NOT_ENABLED` y no se inventó transferencia de reservas.
- **Probado localmente:** Architecture 2/2, Contract 9/9, Unit 372/372, Security 26/26, Integration 439/439; total **848/848**, 0 fallidas, 0 omitidas. TRX en `test-results/recurring-writes-vehicles-70038f1/` con SHA-256 en [`docs/candidato-escrituras-vehiculos-70038f1.md`](candidato-escrituras-vehiculos-70038f1.md).
- **No disponible en Azure:** la rama no se desplegó; las banderas siguen apagadas. **No acreditado desde Android:** no hay repositorio móvil aquí.
- **Sigue bloqueado:** las cinco escrituras restantes, la emisión de claves de idempotencia (C08), el registro de vehículos y la reprogramación. Gate SDD-1 **NO APROBADO**.
- Sin push, merge, despliegue ni cambios de infraestructura; `opencode.json` se preservó sin commit.

## 10. Ampliación: escrituras restantes, C08 y Azure Maps

Fecha 08/12/2026. Rama `feature/recurring-writes-vehicles`. Los apartados 1–9 describen SHA anteriores; este resume los incrementos vigentes.

- **Escrituras recurrentes restantes (`de195a6`):** `PATCH /trips/{tripInstanceId}`, `POST /trips/{tripInstanceId}/cancel`, `POST /trips/{tripInstanceId}/bookings` y `POST /bookings/{bookingId}/cancel`, cada una con bandera propia por defecto `false`. Se aplican los límites ratificados, la cancelación restituye capacidad exactamente una vez y la reprogramación sigue devolviendo `409 RESCHEDULE_NOT_ENABLED`. Evidencia: 921/921 pruebas locales, TRX en `test-results/recurrentes-writes-de195a6/`.
- **C08 (`f3162c3`):** `POST /api/v1/idempotency/keys` emite credenciales deterministas de 24 h, reemite sin renovar, detecta conflicto de intención y se verifica dentro de las siete escrituras; un resultado terminal se reproduce sin repetir la mutación. Evidencia: 940/940 pruebas locales, TRX en `test-results/recurrentes-c08-f3162c3/`. Las dos propuestas de recuperación/reconciliación siguen separadas y no ratificadas.
- **Azure Maps (`b996213`):** se integró el adaptador de `a8780c4`; `Maps:Provider` elige `Mock` (solo Testing) o `AzureMaps`; la búsqueda devuelve el proveedor configurado y el validador conserva límites, privacidad y guardas. Las cuatro rutas se probaron con upstream controlado; **no** se llamó a Azure Maps real. Evidencia: 951/951 pruebas locales, TRX en `test-results/maps-azure-b996213/`.
- **Conteos vigentes:** runtime normal **37** rutas; operaciones recurrentes de producto **14/14**; C08 implementado **1/3**; operaciones habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure con estas rutas **0**; llamadas reales a Azure Maps **0**.
- **Pendientes:** ratificación del contrato, firma/rotación/revocación de credenciales, purga y búsqueda durable más allá de 7 días, AccountId/token Entra con RBAC y cuota, versiones upstream, licenciamiento/caché, validación remota con Ulises, URL HTTPS de Azure Testing y bundle ausente.
- **Límites:** sin push, merge, despliegue, Azure real, proveedores reales ni cambios de infraestructura; `opencode.json` se preservó sin commit. Gate SDD-1 **NO APROBADO**.

## 11. Estado de Content Safety, recomendaciones y PUSH/FCM

Detalle y bloqueos exactos en [`docs/estado-proveedores-restantes-b996213.md`](estado-proveedores-restantes-b996213.md). Este apartado distingue tres niveles: adaptador implementado, prueba aislada y proveedor real acreditado.

- **Content Safety:** adaptador **Mock** implementado y probado en aislamiento; dos rutas (`/moderation/text`, `/moderation/image`) apagadas por defecto y restringidas a `Testing`; **proveedor real no implementado ni acreditado**. Faltan autorización/credencial de Azure AI Content Safety, contrato ratificado y dictamen nativo de SkiaSharp/seguridad.
- **Recomendaciones:** motor y adaptador de **laboratorio**; la ruta `POST /api/v1/recommendations/routes` sólo se habilita con `Recommendations:EnablePublicFixtureLab`, Mongo local aislado y loopback. La fuente es el fixture sintético `ML04_PUBLIC_FIXTURE_V1`, **no una fuente definitiva**. Faltan decisión de fuente autoritativa, contrato, autorización por actor y pruebas del motor.
- **PUSH/FCM:** no hay código, contrato, proveedor ni credenciales. Se documentaron **cinco propuestas no implementadas** (registro y revocación de dispositivo, bandeja, marcado de lectura y preferencias) y cinco eventos candidatos. Faltan decisión de proveedor, consentimiento, retención y contrato OpenAPI.
- **Conteo de proveedores reales acreditados:** Azure Maps **0**, Content Safety **0**, PUSH/FCM **0**. Sólo hay pruebas con upstream controlado o Mock; ninguna sustituye una llamada real autorizada.
- **Límites:** sin push, merge, despliegue, recursos Azure, secretos nuevos ni cambios de infraestructura; `opencode.json` se preservó sin commit.
