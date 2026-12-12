# MAPS-001 - Memoria del modulo

## 2026-11-26

- Coordinacion autorizo especificacion, arquitectura,
  contrato candidato y preparacion de pruebas simuladas.
- Posteriormente autorizo commit y push documental
  en feature/maps-001-azure-maps.
- Se creo un worktree independiente desde origin/main.
- Commit base: a95e62e.
- DELETE-001 permanece aislado en su PR Draft #7.
- Se incorporaron documentos SDD y OpenAPI candidato.
- Azure Maps real permanece deshabilitado.
- Presupuesto adicional: 0 MXN.

## 2026-12-08 - adaptador Azure Maps integrado

- Rama `feature/recurring-writes-vehicles`. Commit de codigo y pruebas:
  `b996213`. Se reutilizo `a8780c4` sin modificar su comportamiento.
- `Maps:Provider` selecciona `Mock` (solo Testing) o `AzureMaps`; cualquier
  otro valor falla al iniciar. `Maps:Enabled` sigue en `false` por defecto.
- Azure exige `Maps:Azure:AccountId` y lee el token de
  `Maps:Azure:AccessToken` o `AZURE_MAPS_ACCESS_TOKEN`; no se versiona ningun
  secreto.
- La busqueda devuelve el proveedor configurado y el OpenAPI candidato declara
  `provider` con enum `[mock, azure-maps]`.
- El validador conserva las reglas estrictas del mock y valida respuestas Azure:
  textos acotados, pais, coordenadas, ruta `LineString` de 2 a 100000 puntos con
  origen y destino exactos y proveedor esperado.
- Pruebas nuevas: 5 unitarias del adaptador y 4 de integracion con upstream
  controlado (las cuatro rutas, `503` por credencial/`401` remoto y `502` por
  geometria incoherente). No se llamo a `atlas.microsoft.com`.
- Cinco suites: Architecture 2/2, Contract 9/9, Unit 463/463, Security 26/26 e
  Integration 451/451; total 951/951. TRX en
  `test-results/maps-azure-b996213/`; detalle en
  `docs/candidato-azure-maps-b996213.md`.
- Sin llamada real, sin recursos Azure, sin despliegue, sin push ni merge.
  Persisten identidad administrada, RBAC, cuota, versiones upstream,
  licenciamiento/cache y ratificacion del contrato.

## Decisiones abiertas

- Identidad administrada y RBAC efectivo.
- Cuota gratuita y limites globales.
- Versiones y operaciones upstream definitivas.
- Proveedor cartografico Android.
- Licenciamiento, atribucion y cache.
- Autorizacion para primera llamada real.
- Revision del contrato por coordinacion y Android.

## Restricciones

Sin merge, despliegue, recursos Azure nuevos,
datos reales, entrenamiento ML ni gastos adicionales.
