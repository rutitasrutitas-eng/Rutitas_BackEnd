# Candidato del lote de siete lecturas — 8b46625 → dff12a4f

**Proyecto:** Rutitas Backend (este repositorio).
**Fecha:** 08/12/2026.
**Rama:** `feature/recurring-writes-product`.
**Alcance:** revisión local del candidato de siete lecturas; sin push, sin merge, sin despliegue y sin proveedores reales.
**Estado:** evidencia focalizada; **la regresión e integración del candidato completo siguen pendientes**.

## 1. SHA exactos

| Papel | SHA completo | Descripción |
|---|---|---|
| Base desplegada en Azure | `8b466256e7cee7400f6c83becab6566df1490cfd` | Revisión confirmada por Uli en Azure Container Apps. |
| Candidato propuesto | `dff12a4f7e30b7f000a74a01316f97d6a9c95551` | Incluye el correctivo no-store del perfil y las escrituras de publicación ya incorporadas y bloqueadas. |
| Correctivo atómico no-store | `dff12a4` (padre `74217b3`) | 2 archivos, 50 inserciones: middleware en `Program.cs` y pruebas en `ApiFlowTests.cs`. |

Commits entre base y candidato:

```text
dff12a4 fix(api): prevent caching unauthorized profile responses
74217b3 docs(recurring): trace the 14 v0.3 operations and record evidence
fdab5f0 feat(recurring): expose owner publication create and update writes
57bc426 feat(recurring): persist a publication creation receipt atomically
4ed97b0 feat(recurring): prepare transactional publication persistence
```

> **Advertencia de composición:** `dff12a4f` **no** es un lote aislado de lecturas. Se apoya en `fdab5f0`, que incorpora el código de `POST`/`PATCH` de publicaciones. Ese código viaja en el candidato, pero permanece **apagado por defecto** y la evidencia HTTP de la sección 4 demuestra que no muta. Si se requiere un candidato que solo contenga el correctivo de lecturas, debe aplicarse únicamente el commit `dff12a4` sobre `8b46625` (50 líneas, sin código de escrituras).

## 2. Diff `8b46625..dff12a4`

```powershell
git diff --stat 8b46625 dff12a4
git diff 8b46625 dff12a4 -- Rutitas.Api
```

Resultado: **12 archivos, 1166 inserciones, 33 eliminaciones**.

| Grupo | Archivos | Cambio |
|---|---|---|
| Correctivo siete lecturas / no-store (`dff12a4`) | `Rutitas.Api/Rutitas.Api/Program.cs`, `tests/Rutitas.IntegrationTests/ApiFlowTests.cs` | Middleware que fija `Cache-Control: no-store` en `GET /api/v1/users/me` antes de la autenticación; 4 casos nuevos de prueba. |
| Escrituras de publicación incorporadas (`4ed97b0`, `57bc426`, `fdab5f0`) | `PublishedRoutesController.cs`, `PublicationService.cs`, `MongoPublicationAuthority.cs`, `MongoPublicationQueries.cs`, `PublicationCreationProductHttpTests.cs`, `PublishedRoutesRuntimeHttpTests.cs`, `BackendHttpInventoryTests.cs`, `Program.cs` | `POST`/`PATCH` con JWT, autoridad de cuenta/titularidad, idempotencia por recibo, transacción, versión y banderas independientes. **Bloqueadas por defecto.** |
| Documentación (`74217b3`) | `docs/informe-preguntas-profesor-backend.md`, `docs/trazabilidad-recurrentes-v03.md`, `memoria.md` | Matriz de las 14 operaciones y respuestas al profesor. |

### 2.1 Correctivo atómico de no-store (`dff12a4`)

```diff
 app.UseHttpsRedirection();
 app.UseRouting();
 Rutitas.Api.Maps.MapsRegistration.Use(app);
+// Authorization can return 401 before the profile action executes.
+app.Use(async (context, next) =>
+{
+    if (HttpMethods.IsGet(context.Request.Method) &&
+        string.Equals(context.Request.Path.Value?.TrimEnd('/'), "/api/v1/users/me", StringComparison.OrdinalIgnoreCase))
+    {
+        context.Response.Headers.CacheControl = "no-store";
+    }
+
+    await next(context);
+});
 app.UseAuthentication();
 app.UseRateLimiter();
 app.UseAuthorization();
```

La prueba `ApiFlowTests.UnauthorizedProfileDisallowsCaching` cubre `/api/v1/users/me` y `/api/v1/users/me/`; `ProfileResponseDisallowsCaching` cubre los roles `driver` y `passenger`.

### 2.2 Bloqueo de escrituras en el candidato

`PublishedRoutesController.Create` y `Update` comienzan con:

```csharp
Response.Headers["Cache-Control"] = "no-store";
if (!configuration.GetValue<bool>("Recurring:EnableWrites"))
    return Error(404, "NOT_FOUND");
```

Las lecturas usan una bandera distinta (`Recurring:EnableReads`), por lo que encender escrituras no enciende lecturas ni viceversa. El valor por defecto del repositorio es `false` para ambas.

## 3. Resultados de regresión focalizada

Compilación Release: **0 advertencias, 0 errores**.

| Corrida | TRX | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---|---:|---:|---:|---:|---|
| `ApiFlowTests` (no-store y sesión) | `api-flow-no-store-auth.trx` | 8 | 8 | 0 | 0 | `D9818F25B05258EBC3CF98CE783765844F2DC05D5EE6AC60E1D9778DED65941E` |
| `PublishedRoutesRuntimeHttpTests` (siete lecturas y banderas) | `seven-reads-http.trx` | 3 | 3 | 0 | 0 | `7B6640BA4E1ED65A499CFD54504C2A4A7B1CF1C94BE76BF7F2AFC9E2064CE2CF` |
| `WritesStayDisabledUnlessTheRuntimeOptsIn` (mutaciones) | `mutations-blocked.trx` | 1 | 1 | 0 | 0 | `9083FEBB0B69639E460D8878A9F75D095CCAA4A040BFF118F6CDEC1DEB83D9FE` |
| **Total focalizado** | — | **12** | **12** | **0** | **0** | — |

Entorno: Windows, .NET SDK `10.0.404`, Docker `25.0.2`, MongoDB `7.0.45`, replica set local `rs0` en `127.0.0.1:27018`, fecha `2026-12-08`. Artefactos en `test-results/siete-lecturas-dff12a4/`.

**Los 8/8 de `ApiFlowTests` acreditan el correctivo focalizado de no-store** (4 casos afirman la cabecera y 4 confirman que registro, logout, revocación y rutas no se rompieron). No sustituyen la regresión completa.

### 3.1 Lo que sigue pendiente

- Regresión completa de las cinco suites sobre `dff12a4f` (los 827/827 históricos corresponden a `fdab5f0` y no se reutilizan como evidencia del candidato).
- Integración completa del candidato; el host paralelo local agotó memoria en la corrida histórica y requiere la misma mitigación documentada.
- Evidencia remota de CI por SHA.
- Cualquier despliegue del candidato en Azure.

## 4. Evidencia HTTP de que las mutaciones recurrentes permanecen bloqueadas

`PublishedRoutesRuntimeHttpTests.ReadsUseProductAuthenticationAndFlagWithoutEnablingWrites` (2 casos `false/true`) verifica:

| Caso | Resultado esperado | Resultado observado |
|---|---|---|
| `GET` de lecturas sin JWT | `401 Unauthorized` | PASS |
| `POST /api/v1/published-routes` sin JWT | `401 Unauthorized` | PASS |
| `PATCH /api/v1/published-routes/publication` sin JWT | `401 Unauthorized` | PASS |
| Lecturas autenticadas con `Recurring:EnableReads=false` | `404 NotFound` | PASS |
| Lecturas autenticadas con `Recurring:EnableReads=true` e inválidas | `400 BadRequest` | PASS |
| `POST /api/v1/published-routes` autenticado con `Recurring:EnableWrites=false` | `404 NotFound` | PASS |
| `PATCH /api/v1/published-routes/publication` autenticado con `Recurring:EnableWrites=false` | `404 NotFound` | PASS |
| `POST /api/v1/published-routes/publication/trips` | `405 MethodNotAllowed` | PASS |
| `POST /api/v1/trips/trip/bookings` | `405 MethodNotAllowed` | PASS |
| `POST /api/v1/bookings/booking/cancel` | `404 NotFound` | PASS |

`PublicationCreationProductHttpTests.WritesStayDisabledUnlessTheRuntimeOptsIn` envía un cuerpo válido y una clave de idempotencia válida con JWT, y obtiene `404 NotFound`: la escritura de publicación no muta si el runtime no se habilita explícitamente.

`PublishedRoutesRuntimeHttpTests.SixReadsReturnScopedProjectionsFromLocalMongo` verifica además las seis lecturas recurrentes contra MongoDB local con datos sintéticos: listado, detalle, salidas por publicación, detalle de salida, reservas del conductor y reservas propias.

## 5. Infraestructura informada (no verificada desde este repositorio)

Uli confirma que `8b46625` está desplegado en **Azure Container Apps**, con una revisión saludable acreditada **antes del último cambio de escalado**. La configuración actual es **mínimo 0 y máximo 1 réplica**.

Alcance de esa confirmación:

- Es un reporte humano de infraestructura; este repositorio no lo verifica de forma independiente.
- La revisión desplegada es `8b46625`, **no** `dff12a4f`: el correctivo no-store y las escrituras de publicación del candidato **no** están desplegados.
- No hay evidencia de que `Recurring:EnableReads` o `Recurring:EnableWrites` estén encendidas en Azure; el valor por defecto del repositorio es `false`.
- No se declara TLS/HSTS, observabilidad, balanceo, respaldo, rollback ni publicación efectiva de los endpoints recurrentes como verificados.

## 6. Conclusión

El lote de siete lecturas queda evidenciado localmente: seis lecturas recurrentes ya existían en la base y el séptimo perfil recibe el correctivo no-store en `dff12a4f`. Las mutaciones recurrentes permanecen bloqueadas con `404`/`405` en HTTP. El candidato completo **no** tiene aún regresión ni integración completas, y **no** está desplegado en Azure.
