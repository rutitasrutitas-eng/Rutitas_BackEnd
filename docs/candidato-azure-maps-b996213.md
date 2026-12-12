# Candidato: adaptador Azure Maps integrado (`b996213`)

**Proyecto:** Rutitas Backend.
**Rama:** `feature/recurring-writes-vehicles`.
**Commit de código y pruebas:** `b996213` (`feat(maps): integrate Azure Maps adapter behind configuration`), 08/12/2026.
**Origen reutilizado:** `a8780c45a9cee57e082410277f308c21f5e5f8d5` (`feat(maps): prepare Azure Maps REST provider`), sin cambios de contrato ni llamadas reales.
**Contrato de referencia:** `specs/015-maps-001-azure-maps/contracts/openapi-maps-001.yaml` (candidato, sin ratificar).
**Estado:** integración local con upstream controlado y pruebas verdes; no se llamó a Azure Maps real ni se desplegó nada.

## 1. Alcance integrado

- `AzureMapsProvider` reutilizado desde `a8780c4`: búsqueda difusa, geocodificación, geocodificación inversa y direcciones; cliente HTTP dedicado con redirecciones deshabilitadas y token inyectado.
- Registro en DI según `Maps:Provider`:
  - `Mock` (predeterminado) sólo en `Testing`.
  - `AzureMaps` exige `Maps:Azure:AccountId` válido y usa `Maps:Azure:AccessToken` o la variable de entorno `AZURE_MAPS_ACCESS_TOKEN`.
  - Cualquier otro valor falla al iniciar; `Maps:Enabled` sigue en `false` por defecto.
- `MapsRuntime` valida el proveedor, expone el nombre canónico (`mock` o `azure-maps`) y conserva timeout, límites por usuario y límite global.
- La búsqueda ya no devuelve `provider: "mock"` fijo; devuelve el proveedor configurado y el OpenAPI candidato declara `provider` con enum `[mock, azure-maps]`.
- `MapsOutputValidator` conserva las reglas estrictas del mock y añade validación para Azure: identificadores y textos acotados, país de dos letras, coordenadas válidas, ruta `LineString` de 2 a 100 000 puntos con origen y destino exactos y proveedor esperado. Una respuesta incoherente devuelve `502`.

## 2. Configuración sin secretos

Variables de entorno (o configuración equivalente del entorno; no se versiona ningún valor):

```text
Maps__Enabled=true
Maps__Provider=AzureMaps
Maps__Azure__AccountId=<GUID de la cuenta; no es secreto>
Maps__Azure__AccessToken=<token Entra ID con ámbito https://atlas.microsoft.com/.default>
AZURE_MAPS_ACCESS_TOKEN=<alternativa al anterior>
```

El token se solicita al inicio de cada operación y no se registra. Sin token, el adaptador responde `503`; con `401`, `403`, `429` o `5xx` del upstream también `503`, sin reenviar el cuerpo remoto. `Maps:Enabled=false` mantiene las rutas en `503`.

## 3. Pruebas con upstream controlado

- `AzureMapsProviderTests` (5): búsqueda codificada y filtrada por país, geocodificación y geocodificación inversa con orden longitud/latitud, direcciones con unión de tramos, errores sin filtrar cuerpo remoto y cabeceras `Bearer`/`x-ms-client-id`.
- `MapsAzureHttpTests` (4): las cuatro rutas del runtime con un `HttpMessageHandler` simulado; búsqueda devuelve `provider: azure-maps`; geocodificación, geocodificación inversa y direcciones responden `200`; `401` del upstream se normaliza a `503`; geometría incoherente devuelve `502`; token ausente devuelve `503`.
- Las 104 pruebas de Maps (mock, transporte, privacidad, runtime y Azure) permanecen verdes. No se hizo ninguna petición a `atlas.microsoft.com`.

## 4. Evidencia de las cinco suites

TRX en `test-results/maps-azure-b996213/`:

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Architecture | 2 | 2 | 0 | 0 | `3302BDA3A0F4D7CC5F067AE991ACC21A147864BB3E416C9FBF75A330DA8C62D7` |
| Contract | 9 | 9 | 0 | 0 | `7D7575EA98E12CF2ABCA25D25F2E04B98F656BF25389123A8DC00A9AE2D82BF9` |
| Unit | 463 | 463 | 0 | 0 | `A3E64D3871707F2B2F544A080BF99A06745C1BC5DB16084FDA5A5CF70B8012CA` |
| Security | 26 | 26 | 0 | 0 | `61503A968135AD53B565B55C317B8833F3EB9F8F1631488B6E741F62358D1016` |
| Integration | 451 | 451 | 0 | 0 | `4F2B554370C7C2C4AE69283B4A912D6753F7D73294A79D07B059D35AF6A66154` |
| **Total** | **951** | **951** | **0** | **0** | — |

Entorno: Windows, .NET SDK 10, Mongo local 7 en `rs0`/`rs000000000001`, serialización local de xUnit por memoria. Compilación Release con 0 advertencias y 0 errores.

## 5. Límites y pendientes

- **No verificado contra Azure Maps real.** Falta el `AccountId`, un token Entra autorizado y la confirmación de RBAC/cuota; no se creó ningún recurso ni secreto.
- Identidad administrada, rotación del token, versiones upstream definitivas, licenciamiento, atribución y caché siguen pendientes de decisión.
- El contrato MAPS-001 y sus gates no están ratificados; esta entrega no los aprueba.
- Sin push, merge, despliegue, Azure real, proveedores reales ni cambios de infraestructura. `opencode.json` y los artefactos locales permanecen sin commit.
