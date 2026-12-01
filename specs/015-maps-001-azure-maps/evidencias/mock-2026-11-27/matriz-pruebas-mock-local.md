# MAPS-001 - Resultado de matriz local Mock

Decision: desarrollo/pruebas/commit local autorizados. Verificacion: parcial respecto al alcance completo. Tipo: simulada. No ratifica el contrato ni sustituye la matriz candidata original.
Entorno y referencia: README.md de estas evidencias; test-inventory.csv contiene los nombres exactos de los casos .NET. Los nombres de metodos abajo son referencias al inventario, no nuevos casos.

| ID | Esperado | Obtenido y evidencia | Estado local |
|---|---|---|---|
| MAP-V01 | Busqueda 200 | Search_Returns200 | PASS_MOCK |
| MAP-V02 | Busqueda invalida 400 | InvalidQuery_Returns400 | PASS_MOCK |
| MAP-V03 | 200 lista vacia | UnknownSearch_ReturnsEmpty | PASS_MOCK |
| MAP-V04 | Geocode 200 | Geocode_Returns200 | PASS_MOCK |
| MAP-V05 | 404 direccion ausente | UnknownPlace_Returns404 | PASS_MOCK |
| MAP-V06 | Reverse 200 | Reverse_Returns200 | PASS_MOCK |
| MAP-V07 | Coordenadas invalidas 400 | InvalidQuery_Returns400, InvalidDirections_Returns400 | PASS_MOCK |
| MAP-V08 | Directions 200 | Directions_ReturnsMockGeoJson | PASS_MOCK |
| MAP-V09 | Waypoints excedidos 400 | TooManyWaypoints_Returns400 | PASS_MOCK |
| MAP-V10 | Recorrido inexistente 404 | StationaryRoute_Returns404 (regla Mock) | PASS_MOCK |
| MAP-V11 | DTO y GeoJSON conformes | Complement_ResponseFieldSchemas, Directions_ReturnsMockGeoJson; OpenAPI y ejemplo validados. No validacion automatica de todos los cuerpos HTTP contra YAML | PARTIAL |
| MAP-V12 | JWT ausente/invalido 401 | MissingJwt_Returns401, InvalidJwt_Returns401, Complement_InvalidJwt | PASS_MOCK |
| MAP-V13 | 403 sin autorizacion | Complement_ForbiddenWithoutSubject prueba directa del controlador, no JWT HTTP | PARTIAL |
| MAP-V14 | 429 con Retry-After | LookupRateLimit_Returns429, DirectionsRateLimit_Returns429, GlobalRateLimit_AppliesAcrossUsers, LookupRateLimit_IsolatedByUser | PASS_MOCK |
| MAP-V15 | 503 proveedor indisponible | ProviderErrors_AreNormalized, Complement_ProviderErrors | PASS_MOCK |
| MAP-V16 | 504 timeout | ProviderErrors_AreNormalized, Complement_ProviderErrors | PASS_MOCK |
| MAP-V17 | Cancelacion propagada | Provider_PropagatesCancellation, CallerCancellation_IsPropagated, InFlightCancellation_IsPropagated; sin desconexion HTTP/Kestrel demostrada | PARTIAL |
| MAP-V18 | Sin acceso real sin identidad | RealProvider_IsRejected, Complement_DisabledNeverCallsProvider; identidad Azure no verificada | PARTIAL |
| MAP-V19 | Tokens y secretos no expuestos | Complement_LogsExcludeSyntheticInputs, ProblemDetails; Gitleaks y revision independiente pendientes | PARTIAL |
| MAP-V20 | Logs minimizados | Complement_LogsExcludeSyntheticInputs en Testing, sin logs de infraestructura | PARTIAL |
| MAP-V21 | Sin reintento no transitorio | ProviderErrors_AreNormalized y Complement_ProviderErrors verifican una llamada ante fallo sintetico | PASS_MOCK |
| MAP-V22 | Sin persistencia | Diseno en memoria sin cache/persistencia de resultados; no auditoria de almacenamiento independiente | PARTIAL |
| MAP-V23 | Proveedor real deshabilitado | DefaultRuntime_IsDisabled, EnabledOutsideTesting_IsRejected, RealProvider_IsRejected, Complement_DisabledNeverCallsProvider; sin captura de red ni comprobacion de presupuesto externo | PARTIAL |
| MAP-V24 | Upstream invalido 502 | ProviderErrors_AreNormalized, Complement_ProviderErrors | PASS_MOCK |

Balance: 16 PASS_MOCK / 8 PARTIAL / 0 NOT_RUN en esta evaluacion de escenarios. PARTIAL no significa aprobado para produccion.
Los 130 casos nuevos son casos automatizados distintos, no 130 escenarios SDD independientes.

## Trazabilidad de tareas originales

- T01: rama/base independiente verificada. T02-T07: conciliacion, Azure, costos y licencia pendientes.
- T08-T11: operaciones y contrato candidato verificados localmente. T12: congelacion pendiente.
- T13-T18 y T22: implementados en Mock con pruebas; ver limitaciones de MAP-V13/V17. T19-T21: no implementados, fuera de autorizacion Mock.
- T23-T24: pruebas unitarias y HTTP ejecutadas. T25-T26: parciales respecto al alcance integral; pruebas locales aprobadas.
- T27: OpenAPI candidato validado. T28-T29: evidencia local parcial; sin monitor de red independiente, Gitleaks pendiente y privacidad externa no verificada.
- T30-T33: pendientes, prohibidas llamadas reales sin autorizacion. T34: commit local autorizado; push/PR no autorizados para MAPS. T35: no desplegar.

## Requisitos y criterios

RF-01 a RF-04: PASS_MOCK por V01-V10. RF-05: DTO Backend implementado; consumo Android pendiente (V11). RF-06: errores normalizados; V13/V17 parciales.
RNF-01/03/04/06/08/09: evidencia parcial. RNF-05: limites locales por usuario/global configurables, no distribuidos. RNF-07: sin reintentos Mock. RNF-02: identidad Azure no verificada.
CA-01/02/03/04/07: evidencia local Mock; CA-05/06/10: alcance local, sin certificacion externa; CA-08/09 pendientes. No aprobacion de gates oficiales.

## Limitaciones tecnicas

Limite de cuerpo 16 KiB y global 100/min son decisiones experimentales. Timeout del proveedor no acota recepcion lenta del cuerpo; limites de transporte Kestrel pendientes. Validacion de campos JSON/UTF-8 probada para casos incluidos, no fuzzing exhaustivo. Sin generacion OpenAPI automatica comprobada. Mock no usa red de calles; no se permite navegacion real. No se modifica Android, AAB ni infraestructura.
