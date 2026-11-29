# Matriz de conciliación contractual — BACKEND-RECURRENT-05 / publicación documental

Fecha de corte: 28/11/2026. Contrato 0.2.0-candidate sin modificación. Estado: revisión bilateral parcial; respuesta específica de Byron pendiente; Ame favorable con observaciones y conformidad condicionada para DTO y flujos. No existe aprobación tripartita documentada.

Fuentes: OpenAPI v0.2 y sus documentos, ANDROID006 (pasos 839-DP a DS), mensajes de Ame y DaRa aportados por Mark. No se presume correspondencia de clases no inspeccionadas.

## 1. Operaciones, responsabilidades, dependencias y aceptación

Prefijo /api/v1. Todas requieren JWT; las seis escrituras requieren Idempotency-Key. Distribución propuesta, no asignación definitiva. Las referencias REC remiten a `matriz-validacion.md` y D a `compatibilidad-y-decisiones.md`.

| Método y ruta | Responsable propuesto | Coordinación | Regla de negocio | Criterios REC | Dependencias / decisiones |
|---|---|---|---|---|---|
| GET `/published-routes` | Mark | Ame: listado y filtros; Byron: visibilidad | JWT, scope visible/mine y titularidad; no datos privados | REC-12,20,27,45 | D01,D03,D09,D12 |
| POST `/published-routes` | Mark | Ame: publicación; Byron: elegibilidad | Actor desde sub, patrón válido, sin salidas automáticas | REC-12,33,34,42,43 | D03,D05,D09,D11,D15 |
| GET `/published-routes/{publishedRouteId}/trips` | Mark | Ame: selector de fecha; Byron: visibilidad | Filtro/rango, orden UTC e ID, titular puede ver no reservables | REC-14,27,29,30,50 | D03,D04,D05,D12,D15 |
| POST `/published-routes/{publishedRouteId}/trips` | Mark | Byron: capacidad/ocurrencia; Ame: alta | Titular, publicación activa, fecha futura, zona, saldo independiente | REC-15,16,19,29,37,38,42,44 | D04,D05,D06,D10,D11,D15 |
| GET `/trips/{tripInstanceId}` | Mark | Ame: disponibilidad; Byron: saldo | Disponibilidad informativa, no garantía; visibilidad | REC-14,19,27,29,44 | D04,D06,D12,D14 |
| PATCH `/trips/{tripInstanceId}` | Mark | Byron: serialización; Ame: edición | Titular, versión, salida futura, capacidad >= ocupación; horario bloqueado con activas | REC-36,39,40,41,42,44,48,49 | D06,D08,D09,D10,D11,D15 |
| POST `/trips/{tripInstanceId}/bookings` | Byron / Mark | Ame: intención, confirmación y reintento | JWT sub, saldo, unicidad y resultado atómicos; clave estable | REC-01–06,09–10,12–14,21–23,25–26,28,32,46–47 | D07,D08,D10,D11,D12,D14 |
| GET `/trips/{tripInstanceId}/bookings` | Mark | Byron: propiedad; Ame: panel conductor | Solo titular de salida, DTO mínimo; paginación | REC-11,12,27,50 | D07,D12,D14 |
| GET `/bookings/me` | Mark | Ame: mis reservas; Byron: aislamiento | Solo sub, no importación automática de legacy | REC-11,12,17,18,28,50 | D03,D07,D13,D14 |
| POST `/bookings/{bookingId}/cancel` | Byron / Mark | Ame: cancelación y reconciliación | Solo titular; transición y devolución única, 204 repetible | REC-07,08,11,21–24,26,32,46 | D07,D08,D10,D11,D12 |
| PATCH `/published-routes/{publishedRouteId}` | Mark | Ame: edición; Byron: concurrencia | Titular, expectedVersion, patrón combinado; no reescribir salidas | REC-34,35,36,42,43,49 | D05,D09,D11,D15 |

## 2. Conciliación de los 17 esquemas

Los nombres Android son candidatos excepto los citados en los documentos de Ame. El tipo definitivo de cada DTO se revisará contra el código real y la matriz Room; no se declara compatibilidad ejecutada.

| Esquema OpenAPI | Campos requeridos | Correspondencia candidata Android | Regla / pendiente |
|---|---|---|---|
| ResourceId | Tipo escalar | String remoto opaco; mapping local por cuenta/recurso | No convertir a Long ni confundir con Room id. |
| CatalogRouteId | Tipo escalar | RouteTemplate ↔ catálogo (hipótesis) | ObjectId 24 hex; nullable solo cuando el esquema contenedor lo permite. |
| Location | name, lat, lng | Ubicación de origen/destino | name, lat, lng; no asumir lon ni inventar coordenadas. |
| PublishedRoute | publishedRouteId, catalogRouteId, origin, destination, recurring, days, departureLocalTime, timeZoneId, defaultCapacity, status, version | RideOffer / RouteEntity: correspondencia candidata | IDs separados; recurring/days, hora, zona, defaultCapacity, status, version; llegada ausente. |
| TripInstance | tripInstanceId, publishedRouteId, serviceDate, departureAtUtc, timeZoneId, capacity, availableSeats, status, bookingEnabled, version, departureLocalTime | TripInstanceEntity propuesta / trip_instances | Mapear tripInstanceId; serviceDate, hora local, UTC, capacidad, saldo, status, bookingEnabled, version. |
| CreateBookingRequest | seats | Comando de BookingRepository.reserve | Solo seats; pasajero desde JWT y salida desde path. |
| Booking | bookingId, tripInstanceId, seats, status, createdAtUtc, cancelledAtUtc | Booking / BookingEntity | Remoto requiere tripInstanceId; CONFIRMED/CANCELLED; legacy local no entra; sin passengerId en DTO propio. |
| DriverBooking | bookingId, tripInstanceId, passengerId, seats, status, createdAtUtc, cancelledAtUtc | Fila del panel conductor | Incluye passengerId remoto; sin email/teléfono/tokens; verificar necesidad de nombre. |
| Problem | type, title, status, traceId, code | DTO error Retrofit / resultado de dominio | code estable, traceId, status; distinguir rechazo terminal de resultado incierto. |
| PublishedRoutePage | items, page, pageSize, total, totalPages | Listado paginado de publicaciones | items PublishedRoute y metadatos; no inferir disponibilidad por publicación. |
| TripPage | items, page, pageSize, total, totalPages | Listado paginado de salidas | items TripInstance y metadatos; selector de fechas. |
| BookingPage | items, page, pageSize, total, totalPages | Listado paginado de reservas propias | items Booking; separar legacy local. |
| DriverBookingPage | items, page, pageSize, total, totalPages | Listado paginado del conductor | items DriverBooking; aislamiento y alcance por salida. |
| CreatePublishedRouteRequest | catalogRouteId, origin, destination, recurring, days, departureLocalTime, timeZoneId, defaultCapacity | Formulario publicación | catalogRouteId requerido pero nullable, origen/destino, recurrencia, hora, zona, capacidad; sin owner/saldo. |
| UpdatePublishedRouteRequest | expectedVersion | Formulario edición publicación | expectedVersion + cambio; solo patrón/hora/capacidad por defecto; no geometría o estado. |
| CreateTripInstanceRequest | serviceDate, departureLocalTime, capacity | Formulario nueva salida | serviceDate, departureLocalTime, capacity; zona de publicación, UTC calculado por servidor. |
| UpdateTripInstanceRequest | expectedVersion | Formulario edición salida | expectedVersion + fecha/hora/capacidad; no IDs/saldo/status; restricciones con reservas. |

## 3. Acuerdos y discrepancias

| Tema | Estado de acuerdo al corte | Cierre requerido / responsable |
|---|---|---|
| Separar catálogo, publicación, salida y reserva | Salida/identidad ratificadas por DaRa; Mark y Ame conformes con separación | Ame confirma mapping concreto; Byron revisa integridad |
| Unicidad por pasajero y salida, capacidad independiente, Backend autoridad conectada | Principios ratificados por DaRa; conformidad Mark/Ame; Byron favorable a los principios, mecanismo pendiente | Byron: validación funcional y mecanismo |
| Identificadores Room separados de remotos | Conformidad Mark/Ame | Definir mapping por cuenta/recurso y generación |
| Cuatro nuevas operaciones | Mark/Ame de acuerdo en evaluarlas; semántica v0.2 no ratificada | Ame revisa DTO; DaRa ratifica alcance; Byron revisa concurrencia |
| Edición sin reducir bajo ocupación ni cambio silencioso de horario | Conformidad Mark/Ame | Byron: invariantes y carreras; DaRa: cancelación/reprogramación |
| PENDING activo vs PENDING_SYNC/RESULT_UNKNOWN | Discrepancia abierta | Ame distingue estados locales; Byron: confirmar si se requiere retención remota, expiración, unicidad y saldo (A02) |
| Version/expectedVersion | Principio favorable Mark/Ame; DaRa acepta observación | Byron: versión y serialización; Ame: UX conflicto 409 (A06) |
| Idempotencia | Propuesta Mark; conformidad de principio de Byron; mecanismo pendiente | Clave actor+intención, fingerprint, replay, reintento, retención/expiración, commit incierto |
| Fecha, zona y llegada | Fecha/hora estructuradas ratificadas; piloto America/Mexico_City candidato | Ame/DaRa: arrival, horizonte, ocurrencias simultáneas y reglas de zona |
| Legacy #11/#12 | Preservación ratificada; Ame/Mark conformes | Room FK nullable candidata; no fechas/ID artificiales, sin recalcular saldo; Byron valida política |
| Elegibilidad conductor, moderación, privacidad y DELETE-001 | Abierto | Mark/Byron/DaRa: permisos del servidor, eliminación, retención, no modificar módulos previos |
| Aprobación por los tres responsables | NO CONFIRMADA | Ame y Byron condicionados; cerrar discrepancias A01–A07 y decisiones de sección 8; no sustituir por aprobación de DaRa |

## 4. Criterios de aceptación y evidencia disponible

La matriz original `matriz-validacion.md` contiene exactamente REC-01 a REC-50, todos NOT_RUN. Se conserva íntegra, sin reclasificar escenarios. REC-16/25/26/31/32/48 dependen además de políticas o implementación fuera de este candidato.

| Tipo | Resultado | Evidencia |
|---|---|---|
| Integridad ZIP y manifiesto | PASS, 8/8 | Consola Windows aportada por Mark |
| Estructura OpenAPI 3.1 | PASS, 11 operaciones/17 esquemas | Consola Windows |
| Ejemplos JSON Schema | 14 positivos y 31 negativos PASS | Consola Windows |
| Validador integral | PASS | Consola Windows, 28/11/2026 12:02:45 local |
| Zona horaria | PASS en entorno de preparación Linux según validation-results.txt; NOT_RUN en Windows | No hay datos IANA Windows en venv; sin instalación |
| Aceptación funcional | 0/50 ejecutados | Matriz original; HTTP, MongoDB, Room no ejecutados |
| CI de rama documental | NOT_RUN | PR no publicado aún; CI histórico no acredita este candidato |

## 5. Dependencias y orden de implementación propuesto (NO AUTORIZADO)

1. Cerrar conciliación de IDs, estados, fechas, roles, errores, alcance PATCH y política legacy. Registrar conformidades y riesgos, ratificar alcance.
2. Autorizar por separado el incremento Backend/Android y migración Room; definir integración con DELETE-001, privacidad y moderación sin alterar módulos consolidados.
3. Diseñar y probar en entorno aislado catálogo/publicación/salidas, restricciones e índices, identidad de ocurrencia y capacidad.
4. Diseñar y probar BYRON-001 (transacción, unicidad, saldo, cancelación, idempotencia y reconciliación) con MongoDB local aislado.
5. Adaptar DTO/Retrofit y Room 6→7 no destructivo; probar mapping, historial y flujos con mocks. No confirmar asiento antes de servidor.
6. Ejecutar escenarios conjuntos, concurrencia, aislamiento, regresión y revisión de seguridad. Resolver fallos y solicitar autorización de integración y despliegue por separado.

## 6. Riesgos y puertas de publicación

| Riesgo | Control propuesto | Puerta |
|---|---|---|
| Sobreventa o doble devolución | Transacción, restricción única, saldo/versionado condicional | Revisión Byron y pruebas REC |
| Confirmación prematura / commit incierto | Intención durable, misma clave, no retry ciego, reconciliación | Revisión Byron/Ame |
| Históricos ambiguos | No reescribir #11/#12, bloquear venta si capacidad no conciliada | Política aprobada y migración probada |
| Cambios de horario o capacidad en conflicto | Restricciones y versionado; cancelación/reprogramación explícitas pendientes | Conformidad equipo |
| IDOR / fuga entre cuentas | JWT sub, titularidad y DTO mínimo | Pruebas de aislamiento |
| Incompatibilidad temporal | Fecha civil, UTC y zona coherentes; llegada/horizonte pendientes | Acuerdo equipo |
| Deploy o gasto accidental | Preflight externo Vercel/Azure y controles de presupuesto; push y PR solo tras constancia | DaRa/Ulises/Mark |

Publicación: rama `feature/backend-recurring-bookings-contract`, únicamente documentación candidata. No merge, implementación, migración, infraestructura, consumo ni despliegue. Presupuesto adicional $0 MXN. El PR debe distinguir explícitamente propuestas y acuerdos pendientes.

## 7. Observaciones Android v0.2 — actualización 28/11/2026 (REC-06.1)

Fuente: mensajes de Ame y ratificación de coordinación de DaRa del 28/11/2026. Ame emite conformidad conceptual favorable y conformidad condicionada para DTO y flujos; DaRa acepta las siete observaciones para conciliación, no autoriza implementación ni ratifica mecanismos aún abiertos. Al corte REC-06.1 no se había recibido conformidad específica de Byron; la respuesta posterior se registra en sección 8. El OpenAPI v0.2 se conserva byte a byte: las propuestas siguientes no son campos ni operaciones vigentes.

| ID | Observación y decisión actual | Propuesta técnica para revisión conjunta | Dependencias / aceptación candidata |
|---|---|---|---|
| A01 | Long local y String remoto separados; acuerdo bilateral, aceptado por DaRa | Correspondencia persistente por cuenta autenticada y tipo de recurso; ID local estable y remoto opaco único dentro del ámbito. Registrar asociación al recibir resultado autoritativo. No convertir Long a String como ID de servidor; no fusionar cuentas. Legacy sin mapping permanece local. | Ame: Room y ciclo de vida; Mark: DTO; Byron: identidad e integridad. REC-17,18,50. |
| A02 | PENDING_SYNC y RESULT_UNKNOWN locales; ninguna intención equivale a confirmación | Intención durable separada de Booking; PENDING_SYNC antes de envío y RESULT_UNKNOWN si el resultado no es determinable. CONFIRMED/CANCELLED remotos según v0.2. Una pérdida de respuesta no autoriza rechazar ni confirmar ni crear otra intención. Política de retención remota PENDING, si se requiere, aún abierta. | Ame: UI/repositorio; Byron: efecto de reserva y recuperación. REC-10,17,23,28,46,47. |
| A03 | Location requiere name, lat, lng; texto local no garantiza coordenadas válidas | Usar catálogo verificado cuando corresponda o selección explícita de punto, con rangos, valores finitos y coherencia del lugar; sin coordenadas ficticias ni (0,0) como sustituto. Si solo hay texto, no publicar en modo conectado hasta resolverlo. Evaluar MAPS-001 solo por su contrato y futura autorización: Mock no sirve como geocodificación real; sin llamadas Azure ni gastos ahora. | Mark/Ame: fuente y validación; DaRa: autorización de proveedor y privacidad. REC-33,49; casos de ubicación textual e inválida por especificar. |
| A04 | Punto de encuentro, precio, vehículo y conductor requeridos por flujos Android; ausentes como datos explícitos de v0.2 | Conciliar campos y origen real: punto de encuentro no equivale necesariamente a origen; precio por asiento y moneda MXN en unidades menores enteras (propuesta, sin cobros); vehículo vinculado y autorizado; perfil mínimo conductor, sin exponer email, teléfono, tokens, documentación ni ubicación privada. Definir snapshot por salida/reserva, visibilidad por rol y fase de reserva, actualización y consentimiento para cambios. No inventar valores por defecto ni agregar campos en silencio (DTO estrictos). | Ame inventario de UI/modelos; Mark diseño DTO y privacidad; Byron precio/capacidad e invariantes; DaRa alcance. Impacta altas, consultas, reserva y panel. Criterios adicionales por acordar, no cuentan como REC ejecutados. |
| A05 | Idempotency-Key durable y reintento de resultado incierto: principio aceptado, mecanismo pendiente | Guardar clave aleatoria, cuenta, método, recurso, payload original y expectedVersion antes del envío; reutilizar exactamente misma intención tras reinicio/reconexión. No registrar token ni datos sensibles. Servidor vincula clave+actor y fingerprint, resultado y mutación atómicos; replay tras comprobar autorización, antes de exigir versión nueva. 409 OPERATION_IN_PROGRESS o 503 ambiguo no es rechazo terminal. Retención, reconciliación al expirar y resultado de commit incierto pendientes; no retry tardío ni clave nueva ciegos. | Byron valida transacción, deduplicación y retención; Ame persistencia/reintento; Mark HTTP/errores. REC-09,10,17,21,22,23,32,42,43,46. |
| A06 | expectedVersion debe provocar resolución visible, no sobrescritura; acuerdo de principio | 409 VERSION_CONFLICT: recuperar recurso autoritativo, mostrar diferencias y pedir confirmación para nueva intención con nueva clave y versión; antes, resolver cualquier resultado incierto de intento previo. GET /trips/{id} para salida; publicación recuperable en listado scope=mine, necesidad de GET de detalle por evaluar. No reenviar automáticamente PATCH con versión nueva. | Mark: contrato y atomicidad; Ame: UX; Byron: carreras de edición/reserva. REC-36,39,40,41,42. |
| A07 | Preservar #11 y #12 sin alterar datos, fechas, IDs o disponibilidad; ratificado | Históricos con tripInstanceId nullable local como candidato de migración; no subir como reservas confirmadas sin relación verificable, no recalcular capacidad ni descontar dos veces, bloquear venta de salidas cuya capacidad no esté conciliada. Sin ejecutar Room 6→7 ni modificar datos existentes. | Ame: migración futura no destructiva; Byron: política de capacidad; Mark: exclusión de DTO conectado. REC-18,19,31,44,50. |

### Puertas y prioridades actualizadas

- Prioridad 1: acordar con Ame los campos reales de sus formularios y flujos, especialmente coordenadas, encuentro, precio, vehículo y conductor; identificar fuente y DTO mínimo. Esta brecha es real: Location requiere name/lat/lng y PublishedRoute/TripInstance/Booking no incluyen esos datos completos.
- Prioridad 2: concretar mecanismos con Byron tras su revisión favorable sobre A02, A05, A06, unicidad, último asiento, cancelación, versionado y política histórica; definir tratamiento de precio y cambios de salida con reservas. No presentar conformidad tripartita definitiva mientras subsistan discrepancias.
- Prioridad 3: ratificar discrepancias y evaluar cambios de OpenAPI solo después de acordar su alcance. No sumar operaciones o escenarios funcionales a los 11/17/50 originales sin decisión expresa. Todas las propuestas de aceptación nuevas permanecen pendientes, no ejecutadas.
- Publicación documental: commit inicial 7198fd5776fa7bb385404143c16356589529e4bf, base Backend ffe93e73381a556ba0ffff48172599fbfd4f51ce; PR Draft autorizado sujeto a preflight de automatizaciones y presupuesto. La conciliación es condicionada y debe quedar visible en el PR. El merge Android c0374d72616925a18f1c2c136905e8cf9b9061ce pertenece a otro repositorio y no modifica la base Backend.
- 45 comprobaciones JSON Schema y validador integral PASS previamente; zona horaria NOT_RUN en Windows; 50 REC NOT_RUN. No se repitieron validaciones ni se implementaron endpoints, migraciones ni servicios externos. Presupuesto adicional 0 MXN. NO-GO productivo.

## 8. Conciliación tripartita — observaciones de DaRa y Byron (REC-06.2)

Fuentes: mensajes de coordinación y revisión BYRON-001 recibidos el 28/11/2026; matriz Android original del paquete ANDROID006; OpenAPI 0.2 validado. Dictamen propuesto: PASS documental previo / conformidad tripartita de principios con observaciones / Gate SDD-1 pendiente. Las decisiones de esta sección prevalecen sobre estados históricos de revisión en secciones anteriores, no sobre el contrato YAML. No hay autorización de implementación ni pruebas funcionales. PR Android #13 abierto, sin merge, no Draft al corte de verificación; Ame debe devolverlo a Draft. DaRa autoriza correcciones documentales en el mismo PR, commit/push/CI condicionados, no nuevas ramas.

### 8.1 Correspondencia de las 9 operaciones lógicas Android con 11 HTTP candidatas

Prefijo común `/api/v1`. Las primeras nueve filas reproducen las operaciones lógicas de la matriz original Android; las últimas dos no aparecen como operaciones independientes allí. Las rutas son las del YAML v0.2, no APIs desplegadas.

| Operación lógica | Método y ruta | Responsabilidad / DTO principal |
|---|---|---|
| Consultar rutas publicadas | GET /published-routes | Backend lista y pagina; Android muestra PublishedRoutePage |
| Publicar una ruta | POST /published-routes | Conductor elegible, CreatePublishedRouteRequest -> PublishedRoute |
| Actualizar ruta propia | PATCH /published-routes/{publishedRouteId} | Propiedad, expectedVersion, UpdatePublishedRouteRequest -> PublishedRoute |
| Consultar salidas | GET /published-routes/{publishedRouteId}/trips | Fecha/visibilidad, TripPage |
| Consultar disponibilidad | GET /trips/{tripInstanceId} | Servidor autoritativo, TripInstance |
| Crear reserva | POST /trips/{tripInstanceId}/bookings | Byron/Mark: unicidad/saldo, CreateBookingRequest -> Booking |
| Consultar mis reservas | GET /bookings/me | JWT sub, BookingPage |
| Consultar reservas de salida propia | GET /trips/{tripInstanceId}/bookings | Titularidad conductor, DriverBookingPage |
| Cancelar reserva | POST /bookings/{bookingId}/cancel | Titularidad, restitución única, 204 |
| Adicional: crear salida | POST /published-routes/{publishedRouteId}/trips | Conductor, CreateTripInstanceRequest -> TripInstance |
| Adicional: editar salida | PATCH /trips/{tripInstanceId} | Conductor, expectedVersion, UpdateTripInstanceRequest -> TripInstance |

No confundir editar una publicación con editar una salida materializada. Ame debe confirmar el flujo para las dos operaciones adicionales; no se agrega un endpoint. Si se requiere editar geometría, zona, estado o cancelar/reprogramar una salida completa, el PATCH actual no lo soporta: decisión explícita antes de cambiar contrato.

### 8.2 Acuerdos, discrepancias y decisiones solicitadas

| ID | Tema | Acuerdo / propuesta para ratificación | Responsable y criterio pendiente |
|---|---|---|---|
| B01 | Estados y SeatRequest | Acuerdo: PENDING_SYNC/RESULT_UNKNOWN son locales, no descuentan capacidad por sí mismos. Propuesta: CONFIRMED única reserva activa remota, CANCELLED terminal; SeatRequest separado de Booking, sin asumir que es una entidad remota ni retiene plazas. Si representa solicitud de aprobación del conductor, definir transición, autorización y operaciones específicas, sin ocultarlas bajo Booking. Byron no recomienda retenciones temporales sin decisión de negocio. | DaRa decide reserva directa frente a solicitud/aceptación y retención; Ame confirma semántica SeatRequest real; Byron valida invariantes. |
| B02 | IDs y mapping | Acuerdo: Long local y String remoto no intercambiables. Propuesta: asociación durable por cuenta y tipo de recurso; ID remoto opaco, único en ámbito; mapping creado al recibir resultado autoritativo. RouteTemplate ↔ Route y RideOffer ↔ PublishedRoute son hipótesis de mapeo de clases, no igualdad ni casting. | Ame inventario de clases/campos/IDs; Mark DTO; prueba futura de reinicio y aislamiento. |
| B03 | Salidas coincidentes | Propuesta v0.2: unicidad de (publishedRouteId, departureAtUtc) canónico; fecha civil + hora + zona deben corresponder a ese instante, rechazar hora ambigua/inexistente. Dos publicaciones distintas a la misma hora no son automáticamente duplicadas; DaRa decide si se permiten salidas paralelas, y reglas de conductor/vehículo compartidos. Si se permiten dos salidas de la misma publicación al mismo instante, requieren identidad adicional explícita, nunca deducida del horario. | DaRa ratifica; Ame/Byron revisan caso de misma fecha/hora, otra fecha, otra publicación, cambio de horario y carrera de creación. |
| B04 | Atomicidad y capacidad | Acuerdo: saldo por salida, una reserva activa por pasajero/salida, última plaza sin sobreventa, cancelación devuelve una sola vez, nueva reserva tras cancelar si reservable. Propuesta técnica: índice único parcial CONFIRMED sobre pasajero+salida, índice de ocurrencia B03, transacción en réplica MongoDB con actualización condicional de estado/fecha/saldo y versión; mutación de reserva, saldo y resultado durable juntos. Cancelación condicionada a transición CONFIRMED -> CANCELLED. | Mark/Byron: verificar soporte y consistencia en futura prueba aislada autorizada; sin código, índices o transacciones ahora. No fallback no transaccional. |
| B05 | Idempotencia y resultado incierto | Acuerdo: misma clave en reintentos, contenido diferente se rechaza, resultado original recuperable. Propuesta: actor+clave únicos, fingerprint de método/recurso/payload/version, permiso antes de replay; persistir resultado con mutación. Ante commit incierto, resolver commit o consultar registro durable según driver; Android conserva intención/clave, no confirma asiento ni crea otra solicitud. Definir retención, vencimiento, búsqueda/replay, errores transitorios y reconciliación; no retry ciego tras expirar. | Mark/Byron mecanismo y retención; Ame persistencia y UX; DaRa política de retención/privacidad. |
| B06 | Versiones/edición | Acuerdo: expectedVersion, no sobrescribir; capacidad no menor que ocupación, sin cambio silencioso de horario con reservas. Propuesta: incrementar versión de salida en mutaciones relevantes, escritura condicional compartida por reserva/cancelación/edición. 409 VERSION_CONFLICT -> recuperar datos, mostrar diferencia, confirmar nueva intención solo tras reconciliar previa. | DaRa decide cancelación/reprogramación y capacidad máxima; Ame UX; Mark/Byron reglas de carrera. |
| B07 | Datos de formularios | Brecha real: Location exige name/lat/lng; YAML no contiene punto de encuentro, precio, vehículo, llegada ni perfil conductor completo. Propuestas A03/A04: coordenadas verificadas/selección explícita, punto de encuentro independiente si procede, precio por asiento entero en unidades menores y moneda (sin cobros), vehículo elegible, perfil conductor mínimo autorizado, política de snapshot por salida/reserva. Sin inventar coordenadas ni datos, usar MAPS Mock como geocodificación real o activar Azure. | Ame entrega inventario exacto de campos, obligatoriedad, origen y visibilidad por pantalla; Mark DTO/privacidad; Byron reglas de precio/consistencia; DaRa alcance. |
| B08 | Históricos | Ratificado: #11/#12 intactas, sin fechas, IDs, relaciones, estados ni saldo artificiales. FK nullable local candidata, no importar confirmaciones ambiguas, no recalcular inventario; bloquear venta si capacidad histórica no conciliada. | Política legacy y futura migración no destructiva por aprobar. |

### 8.3 Puertas

- Las 17 definiciones del YAML y la matriz REC-01 a REC-50 permanecen idénticas. 45 comprobaciones JSON Schema y OpenAPI integral PASS previos; zona horaria NOT_RUN en Windows. No se ejecutaron pruebas nuevas; los 50 REC siguen NOT_RUN. Los criterios de esta sección amplían la discusión, no el conteo formal.
- Pedir a DaRa ratificar B01, B03, B06 y alcance/privacidad de B07; B02/B04/B05 requieren concreción técnica conjunta. No declarar Gate SDD-1 PASS ni implementar hasta autorización específica.
- Publicación Backend: mismo incremento y rama `feature/backend-recurring-bookings-contract`, commit anterior c15112935d21a581ae70b9a3f3a813c9b1f3db40. Push y PR Draft autorizados solo tras confirmar automatizaciones externas Vercel/Azure y presupuesto. PR puede registrar pendientes de conciliación. No modificar workflows, MAPS-001, Content Safety o DELETE-001. No merge, migración, implementación, infraestructura o despliegue. Presupuesto 0 MXN.
