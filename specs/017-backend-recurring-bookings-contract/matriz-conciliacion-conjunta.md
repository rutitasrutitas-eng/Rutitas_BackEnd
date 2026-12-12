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

## 9. Ratificación de DaRa y cambios explícitos respecto de v0.2

Fuentes: mensaje de ratificación de DaRa y confirmación de Ame, 28/11/2026; YAML v0.2 del paquete REC-06 (SHA-256 `CC0E81B2CD231CD8311D0B73752F289FDF300EE662AA7CA232FE4746D3C6D61C`); matriz REC-06.2. No se inspeccionó todavía el inventario de código que Ame prepara. No se certifica correspondencia definitiva de clases Android.

| ID | Negocio ratificado | Pendiente técnico |
|---|---|---|
| B01 | Reserva directa; CONFIRMED única activa, CANCELLED terminal; SeatRequest intención local sin aprobación ni retención; PENDING_SYNC y RESULT_UNKNOWN locales | Ame verifica semántica actual; Mark/Byron definen recuperación y errores |
| B02 | Long y String separados, mapping persistente por cuenta/recurso | Claves, restricciones, reconciliación, aislamiento y ciclo de vida |
| B03 | Unicidad (publishedRouteId, departureAtUtc); distintas publicaciones simultáneas solo sin conflicto de conductor o vehículo; IANA, piloto America/Mexico_City candidato | Definir intervalo de incompatibilidad y control atómico entre publicaciones, incluso cuando llegada no está disponible; horarios ambiguos/inexistentes |
| B04 | Atomicidad, unicidad activa y no sobreventa | Revisar índice parcial CONFIRMED, transacción de saldo/reserva/resultado e invariantes con Byron; pruebas aisladas futuras |
| B05 | Idempotencia durable y recuperación sin confirmar/rechazar por pérdida de respuesta | Fingerprint, autorización antes de replay, retención, expiración, resultado incierto y reconciliación durable |
| B06 | Cancelación del pasajero antes de salida; devolución única; máximo asientos habilitados; mínimo ocupación; expectedVersion; sin cambio silencioso de condiciones; cancelación completa independiente; reprogramación requiere nueva aceptación | Definir reloj, transición de salida, tratamiento de reservas afectadas, entrega de avisos, carrera reserva/cancelación/edición, alcance de cambios; no trasladar reservas |
| B07 | Origen/destino, coordenadas verificadas, encuentro, salida, llegada estimada si disponible, turno, tipo, precio menor entero MXN, vehículo autorizado, perfil público mínimo, capacidad/saldo | Inventario real de Ame, mapeo de DTO, fuentes, privacidad por rol/fase, límites y campos obligatorios |
| B08 | #11/#12 intactas; sin atributos, relaciones o disponibilidad inventados | Diseño futuro de preservación y aislamiento; no migración ahora |

### 9.1 Delta contractual identificado — candidato 0.3 (propuesta de versión, sin YAML nuevo)

| ID | Componente real v0.2 | Cambio necesario/propuesto | Pendiente |
|---|---|---|---|
| C01 | Location: name, lat, lng requeridos | Conservar coordenadas estructuradas; especificar validación de fuente y verificación; encuentro como ubicación separada | Fuente/privacidad; no usar mock como proveedor real |
| C02 | PublishedRoute, CreatePublishedRouteRequest, UpdatePublishedRouteRequest | Incorporar o referenciar turno, tipo, vehículo, condiciones y datos de encuentro/valor predeterminados según inventario; no extender PATCH silenciosamente | Decidir qué es plantilla y qué se materializa en salida |
| C03 | TripInstance, CreateTripInstanceRequest, UpdateTripInstanceRequest | Propuesta: condiciones efectivas por salida, origen/destino/encuentro, precio por asiento (amountMinor entero no negativo sujeto a política de precio cero, currency MXN), vehículo autorizado, turno/tipo, llegada estimada opcional; validar capacidad contra vehículo | Nombres/tipos exactos, límites, obligatoriedad, snapshot y visibilidad; no asumir campos reales Android |
| C04 | Booking, DriverBooking, CreateBookingRequest (solo seats) | Conservar estados remotos; propuesta: fijar condiciones aceptadas o referencia inmutable/versionada; decidir cómo evitar aceptar precio/horario obsoleto (versión de condiciones independiente de saldo o expectedVersion explícito) | No imponer nuevo campo al request hasta acuerdo; no exponer datos privados; no pagos |
| C05 | POST /bookings/{bookingId}/cancel, sin cuerpo, 204 | Precisar cancelación por titular antes de salida según reloj servidor; replay de cancelación previa aun después de salida si autorizado; no doble restitución | Confirmar frontera exacta y si se requiere versión en comando de cancelación |
| C06 | TripInstance admite CANCELLED pero no hay operación de cancelación completa | Candidata POST /trips/{tripInstanceId}/cancel; titular, expectedVersion e Idempotency-Key; tratamiento atómico/consistente de reservas afectadas, bloquear nuevas reservas, avisos durables | Contrato de respuesta (200/202/204), procesamiento acotado y semántica de notificación; revisión Byron/Ame |
| C07 | PATCH /trips/{tripInstanceId} admite fecha/hora/capacidad | Precisar edición sin reservas; con confirmadas, no modificar condiciones silenciosamente. Propuesta de reprogramación: cancelar salida antigua mediante C06 y crear nueva mediante POST existente; nueva reserva voluntaria, sin traslado automático | Definir vínculo opcional y consistencia entre pasos; decidir si hace falta operación específica; no prometer 2 o más endpoints nuevos |
| C08 | Idempotency-Key, replay, OPERATION_IN_PROGRESS en Problem | Definir plazo de retención y recuperación autenticada del resultado, incluida expiración; evaluar si replay basta o se necesita consulta de operación por identificador seguro | No introducir ruta de consulta sin necesidad demostrada; no poner claves en logs/URL |
| C09 | TripInstance, Problem, validación de ocurrencia | Precisar restricción por conductor/vehículo entre publicaciones, versión y errores de conflicto; error de vehículo no elegible o capacidad máxima | Definir intervalo, fuentes autoritativas, códigos y control de carrera |
| C10 | DriverBooking contiene passengerId; PublishedRoute/TripInstance sin perfil público mínimo del conductor | DTO mínimo autorizado para conductor/vehículo, visibilidad de encuentro y coordenadas por rol/fase; no exponer teléfono, correo o ubicación personal innecesaria | Inventario real, privacidad, autorización, DELETE-001 y retención |

Los nombres nuevos son candidatos y no forman parte del YAML v0.2. Las 11 operaciones y 17 esquemas de esa versión permanecen; el conteo de una versión futura se determinará tras conciliación y especificación. Cambios de campos requeridos, restricciones o semántica HTTP pueden romper compatibilidad: mantener la referencia histórica y documentar diferencias, consumidores y estrategia de transición antes de generar un candidato completo.

### 9.2 Criterios adicionales propuestos (todos NOT_RUN; no renumeran REC-01 a REC-50)

- C01/C03: coordenadas ausentes/no verificadas rechazadas sin fabricar valores; precio en entero y moneda MXN; capacidad superior a asientos habilitados rechazada; llegada opcional coherente con salida.
- C04: cambio de condiciones entre consulta y reserva no se acepta silenciosamente; snapshot o referencia inmutable preserva condiciones acordadas.
- C05/C06: cancelación por titular antes de salida; al llegar la salida no se admite una nueva cancelación del pasajero; replay no duplica restitución; carrera entre reserva y cancelación completa no deja confirmadas en salida cancelada; aviso recuperable a cada pasajero afectado sin exponer datos ajenos.
- C07: nueva salida no hereda reservas ni descuenta plazas por ellas; pasajero decide nueva reserva; rechazo por versión obsoleta sin mutación parcial.
- C08/C09: pérdida de respuesta y reinicio mantienen la misma intención y clave; no retry ciego al vencer; operación durable recuperable; conflicto concurrente de conductor/vehículo en distintas publicaciones rechazado conforme a política de intervalos.
- C10: cada rol/fase recibe solo campos autorizados; intentos cruzados entre cuentas no revelan información; #11/#12 intactas.

### 9.3 Inventario Android pendiente y puerta SDD-1

Ame debe entregar filas por pantalla/modelo/campo con ruta de código, clase y propiedad real, tipo, origen, obligatoriedad, visibilidad por rol/fase, persistencia local, validación y DTO candidato. Incluir semántica SeatRequest actual, Booking, RouteTemplate, RideOffer, identificadores, disponibilidad y condiciones de viaje. No completar con datos inventados.

1. Recibir y revisar inventario real y concordancia 9→11 más operaciones justificadas por los nuevos flujos.
2. Conciliar campo por campo DTO, políticas de privacidad, estados, cancelación y reprogramación, intervalos de conflicto y versionado de condiciones.
3. Revisar con Byron el diseño de índices, transacciones, idempotencia y recuperación; no ejecutar pruebas de infraestructura sin autorización específica.
4. Acordar delta y versión explícita, preservar v0.2; validar estructuralmente únicamente el nuevo candidato cuando exista, con ejemplos sintéticos y criterios nuevos documentados NOT_RUN.
5. Registrar conformidad técnica específica de Mark/Ame/Byron y elevar cierre Gate SDD-1 a DaRa; no equivale a autorizar implementación.
6. Publicación documental en rama existente, independiente de Gate SDD-1 y condicionada a automatizaciones externas Vercel/Azure y presupuesto. No crear otra rama ni modificar código, Room, AAB, workflows o módulos consolidados. 0 MXN adicional.

**Estado de evidencia:** 45/45 comprobaciones JSON Schema y validador integral anteriores corresponden solo a v0.2; 50/50 escenarios originales NOT_RUN. No se ha generado ni validado nuevo YAML, ejecutado código, hecho commit o push de esta actualización. El registro local debe consolidarse con el inventario antes del próximo commit para evitar retrabajo.

## 10. Conciliación del inventario 839-EQ / 839-ES.1 y revisión BYRON-001

Estado vigente: negocio B01–B08 ratificado; diseño técnico candidato, **no conformidad definitiva**. Las secciones 1–9 son trazabilidad; sus estados anteriores no prevalecen sobre esta sección. Base local reportada `918bf39024be2adad63907e66eb3ebf3050b3216`. Fuentes: dos Markdown entregados por Ame (no ZIP ni código Kotlin completo), SHA Android inspeccionado por Ame `15417365c923462127b121b34a3f45e77e605e9f`; mensaje Byron sobre C01–C10; OpenAPI v0.2 extraído del ZIP REC-05. La evidencia Android es estática, reconstruida de fragmentos. No se certifica comportamiento exhaustivo. Se propone el siguiente delta para revisión, no un YAML v0.3 aprobado.

### 10.1 Correspondencia de los 17 esquemas existentes

R = requerido propuesto; O = opcional; S = asignado/calculado por servidor; L = solo local. Todo nuevo nombre, tipo, límite y política técnica de esta sección es candidato salvo ratificación explícita B01–B08.

| Esquema v0.2 | Delta propuesto para v0.3 | Fuente / condición |
|---|---|---|
| ResourceId | Conservar string opaco; mapping Long→String por cuenta, entorno y tipo de recurso; no cast | RouteEntity.id, BookingEntity.id; TripInstance nuevo |
| CatalogRouteId | Conservar ObjectId 24 hex o null donde contrato permite; no confundir con publicación | catálogo Backend, sin mapping acreditado desde Android |
| Location | name, lat, lng conservados; añadir referencia verificable de ubicación; servidor resuelve/valida procedencia | origin/destination/stops textuales; GeoPlaces DEMO no válido |
| PublishedRoute | R defaults de precio, turno, tipo, puntos, espera, vehículo; perfil mínimo S; origen/destino/recurrencia existentes | RouteEntity y formulario; plantilla no saldo |
| TripInstance | R condiciones efectivas materializadas, conditionsVersion S, capacidad/saldo S, vehicleRef y perfil mínimo S; llegada estimada O, intervalo de ocupación separado | salida nueva, no reinterpretar RouteEntity.seats |
| CreateBookingRequest | R seats, pickupPointId, acceptedConditionsVersion; actor JWT; no total/estado/propietario desde cliente | ReserveScreen y BookingRepository; v0.2 solo seats |
| Booking | R snapshot inmutable de condiciones aceptadas y total calculado, pickup elegido; cancelReason S cuando cancelada; mantener CONFIRMED/CANCELLED | BookingEntity copia datos; no importar "Hoy" |
| DriverBooking | Igual snapshot pertinente, passengerId y datos mínimos autorizados; no nombre/calificación heredados como prueba de identidad | rol titular; política de datos pendiente |
| Problem | Ampliar códigos de conflicto explícitos (condiciones, punto, vehículo, horario, expiración de operación); distinguir desconocido de rechazo | UI de actualización y retry; códigos exactos pendientes |
| PublishedRoutePage | Mantener paginación; aplicar DTO de visibilidad antes de serializar | listado publicado |
| TripPage | Mantener paginación, visibilidad por actor, salida cancelada visible a afectados | selector de salidas |
| BookingPage | Mantener paginación; snapshot y estado autoritativo actual, no registros históricos ambiguos | reservas propias |
| DriverBookingPage | Mantener paginación; minimizar datos por rol/fase | conductor titular |
| CreatePublishedRouteRequest | R vehicleId autorizado, defaultPricePerSeat, shift, direction, pickupPoints, waitMinutes; ubicación verificable, días/horario | formulario; validación de cuenta y vehículo servidor |
| UpdatePublishedRouteRequest | expectedVersion R; cambios a defaults de futuras salidas; no reescribir salidas materializadas | edición de publicación; decidir geometría/estado por separado |
| CreateTripInstanceRequest | fecha/hora/capacidad existentes; materializar defaults con versión de publicación observada; especificar overrides permitidos y ventana operativa | nuevo flujo; prohibir condiciones no verificadas |
| UpdateTripInstanceRequest | expectedVersion R; edición de horario/condiciones solo sin reservas confirmadas; capacidad >= ocupación y <= vehículo; sin cambiar identidad/publicación | B06; conflicto explícito; transacción |

### 10.2 Inventario de campos y nuevos tipos candidatos

| Campo Android observado | DTO/campo candidato | Obligación y fuente | Validación/visibilidad |
|---|---|---|---|
| origin/destination String | Location | R, referencia de ubicación autorizada | distinto, coords en rango no prueban verificación; no aceptar valores DEMO |
| stops String, extraPoints Set<String>, computedStops List<String> | PickupPoint {pickupPointId, location, order} | R lista no vacía de puntos seleccionables; ID estable en condiciones | orden explícito, no deducir orden de un Set; no asumir origen=encuentro; precisión según rol/fase |
| departure String | departureLocalTime HH:mm, serviceDate date, timeZoneId IANA, departureAtUtc date-time UTC S | R por salida | parseo estricto, rechazar ambiguo/inexistente, futuro según reloj servidor |
| arrival derivada departure+30 | estimatedArrivalAtUtc | O, solo fuente fiable | posterior a salida; no reutilizar 30 min ficticios; no equivale a ventana operativa |
| shift String? | shift enum MATUTINO/VESPERTINO/MIXTO | R candidato | nulos legacy no se completan artificialmente |
| direction String? | direction enum ENTRADA/SALIDA | R candidato | mismo criterio |
| price Int, total Int | Money {amountMinor: integer, currency: MXN} | precio R; total S | conversión exacta pesos*100 cuando fuente en pesos; límite UI 1..999 no es límite API; validar rango y multiplicación con enteros acotados, propuesta precio >0, política final pendiente |
| days String, recurring Boolean | days enum MON..SUN, recurring | R defaults | etiquetas Lun..Sáb se convierten explícitamente, no inventar día domingo ni fecha; política de patrón no recurrente pendiente |
| waitMinutes Int | waitMinutes integer | R candidato, default explícito | UI 5/10/15/20, repositorio rechaza negativos; límite API pendiente |
| Vehicle.brand/model/color/year String | VehiclePublic {vehicleId, brand, model, color, year?} | S desde vehículo autorizado | año String→entero validado; 1990..2027 solo UI; sin placas completas |
| Vehicle.plates String, Session.documents | sin campo público | privado, fuera de este alcance | no enviar documentación, correo/teléfono/placa íntegra en DTO de listado |
| Vehicle.seats Int, RouteEntity.seats Int | enabledPassengerSeats S, capacity R, availableSeats S, confirmedSeats S interno | fuente vehículo autorizado, no selector UI | 1..6 observado no regla global; saldo local no es capacidad total |
| Session.driverStatus, user.name, driverRating, car | DriverPublic {driverRef, displayName, rating?}, VehiclePublic | S; autorización servidor | no confiar en status DEMO, 4.8 fijo, "Mi auto" o nombre suministrado |
| BookingEntity.id, routeId, ownerUserId | bookingId, tripInstanceId, mapping local por cuenta | S IDs remotos; L Long | no fabricar relación legacy; no usar ownerUserId como sub JWT |
| BookingEntity.pickup, seats | pickupPointId, seats | R request | punto pertenece a condiciones vigentes, cantidad positiva y saldo suficiente |
| BookingEntity.origin/destination/departure/shift/direction/driverName/car/total | AcceptedConditions snapshot | S respuesta | conserva condiciones efectivamente aceptadas, no datos privados innecesarios |
| BookingEntity.code, dateLabel | L etiqueta/código visual; eventual código remoto separado si se aprueba | no identidad remota | Hoy no es fecha; no convertir UUID local en bookingId |
| BookingEntity.status | BookingStatus remoto CONFIRMED/CANCELLED | S | PENDING/FINISHED locales heredados no se importan |
| RequestEntity (id, passengerName, rating, pickup, seats, status, routeId, shift, direction, code, validated, passengerType, ownerUserId) | no DTO remoto de aprobación manual en MVP | L legado separado | PENDING/ACCEPTED/REJECTED/CANCELLED; aceptar descuenta saldo sin insertar BookingEntity en método inspeccionado; no migrar automáticamente ni descontar dos veces |
| SeatRequest futuro | L intención con actor, recurso, payload, key, estado sync, resultado | L persistente por cuenta | sin retención, sin aceptación conductor, sin confirmación sin evidencia Backend |

Privacidad: propuesta de catálogo autenticado con datos mínimos de viaje, vehículo y conductor; encuentro de carácter privado solo cuando política lo autorice por fase. Si elegir punto exige conocerlo antes de reservar, mostrar puntos públicos aprobados o resolver un identificador sin revelar ubicación privada; no ocultar al pasajero condiciones esenciales. Definir acceso a snapshot tras cancelación, retención y DELETE-001. No definir campos privados por comodidad de UI.

### 10.3 Respuesta concreta a las cuatro observaciones de Byron

**Cancelación de salida (C05/C06).** Candidato `POST /api/v1/trips/{tripInstanceId}/cancel`, JWT titular, Idempotency-Key, body {expectedVersion, reasonCode}; propuesta 200 con resultado durable y número de reservas afectadas, sin listar PII. En transacción, verificar versión/estado y titularidad; bloquear nuevas reservas mediante escritura sobre misma salida; transición SCHEDULED→CANCELLED y todas las CONFIRMED→CANCELLED, registrar motivo/instante, ajustar ocupación una sola vez, persistir avisos en outbox junto al resultado idempotente. Para una salida cancelada, bookingEnabled=false siempre, aunque availableSeats refleje capacidad menos ocupación (no disponibilidad comercial). Avisos enviados después de commit, reintento con ID estable por reserva/evento; no afirmar entrega por crear evento. Si no se puede garantizar transacción acotada por capacidad autorizada, diseñar protocolo alternativo antes de implementar; no anunciar cancelación completa tras estado parcial. Límite de cancelación del conductor antes de salida propuesto, requiere DaRa. Pasajero: reloj servidor < departureAtUtc, replay autorizado de cancelación previa conserva 204 aun tras límite, transición terminal y restitución una vez; carrera con cancelación global usa mismo punto de serialización. Sin pagos ni reembolsos.

**Reprogramación (C07).** Reutilizar creación de salida existente y cancelación de salida (nueva operación candidata), sin traslado de reservas. Propuesta de edición de salida sin confirmadas bajo versión, manteniendo identidad; si tiene confirmadas, cancelar y generar nueva con ID distinto, nueva aceptación del pasajero. No presentar dos comandos como operación atómica; fallo del segundo deja salida original cancelada y debe ser visible, con recuperación/reintento seguro. Orden, vínculo replacesTripInstanceId opcional, permisos y eventual comando compuesto requieren acuerdo; conflicto de unicidad también aplica a salidas canceladas mientras no se ratifique otra política. No recuperar IDs cancelados ni recrear automáticamente reservas.

**Condiciones aceptadas (C04).** Introducir conditionsVersion independiente de version general (saldo no debe invalidar automáticamente la aceptación). Request seats + pickupPointId + acceptedConditionsVersion. Comparar versión y saldo en la misma transacción; si cambia precio/horario/recorrido/encuentro/vehículo u otra condición relevante, rechazar con 409 candidato CONDITIONS_CHANGED y exigir nueva aceptación, no cambiar payload bajo misma clave. Guardar snapshot inmutable (o referencia inmutable con política de retención) de precio, moneda, total, punto, horario, turno/tipo, recorrido y vehículo autorizado; timestamp servidor. No aceptar total ni identidad declarados por cliente. Snapshot no es pago ni prueba de aceptación de términos legales generales.

**Conflictos de asignación (C09).** Publicación recurrente representa intención/plantilla; no ocupa por sí sola conductor/vehículo. Validar incompatibilidad entre salidas concretas mediante intervalos UTC [inicio, fin), considerando tiempo operativo y margen ratificado; misma publicación/instante único. Dos publicaciones distintas pueden coincidir solo si no comparten recurso incompatible. Llegada estimada es opcional, pero la ventana operativa requiere fuente o duración autorizada antes de permitir una asignación que no pueda comprobarse; no inventar duración por defecto. Propuesta de serialización por conductor y vehículo mediante documentos guard actualizados en transacción con orden determinista, comprobar solapamiento y persistir salida; una lectura de intervalos sin escritura común permite write skew. Índice único compuesto para ocurrencia no sustituye control de solapamiento. Cambios de capacidad, horario, vehículo, creación/cancelación usan mismo protocolo. Política exacta de intervalos, márgenes, elegibilidad y reasignación pendiente. Sin crear índices reales ahora.

### 10.4 Garantías técnicas candidatas (B02/B04/B05)

- Mapping local: clave única (entorno, cuenta autenticada, tipo de recurso, localId), unicidad inversa por cuenta/recurso/remoteId; mapping de trip no se deriva de routeId. No generar IDs para #11/#12, no convertir solicitudes compartidas routeId=0 ni ownerUserId nulo. Limitar por cuenta, recuperación tras reinicio y borrado según política.
- Reserva activa: índice único parcial (passengerId, tripInstanceId) con filtro status=CONFIRMED; ocurrencia índice único (publishedRouteId, departureAtUtc). Identidad y titularidad JWT servidor. En MongoDB futuro con topología que soporte transacciones, actualización condicional sobre salida y creación de booking + resultado idempotente dentro de unidad atómica; conflictos abortan/reintentan conforme a semántica del driver y siempre con misma intención. Verificar 0<=occupied<=capacity y saldo=capacity-occupied. No usar índice parcial sin verificar restricciones de versión/topología; no ejecutar Mongo ni pruebas hoy.
- Idempotencia: clave durable por actor autenticado, espacio de operación/versión con fingerprint canónico que incluya método, recurso, payload y condiciones aceptadas. Para cumplir v0.2 REC-43, no permitir misma clave en otro recurso del mismo actor; diferenciar cuentas. Misma clave/intención reproduce resultado de negocio original; autorización vigente se comprueba antes de replay, no filtrar resultado ajeno. Reuso con otro contenido→409. Persistir resultado en transacción con mutación, incluidos IDs/respuesta original; definir resultados terminales que se registran, errores transitorios y retención. Propuesta de reintentos acotados de commit ante UnknownTransactionCommitResult, sin ejecutar otra mutación bajo clave nueva; lookup durable/replay recupera confirmación. No declarar fracaso por timeout ni por 503. PENDING_SYNC antes de envío, RESULT_UNKNOWN tras incertidumbre; recuperar con clave original; tras expiración, no repetir ciegamente y no interpretar ausencia en lista como prueba de no ejecución. Definir tombstone/retención y consulta autenticada por referencia opaca si replay no basta (sin claves en URL/log). Política pendiente Byron/DaRa; sin nueva ruta de consulta decidida.
- Snapshot/replay: distinguir resultado original de estado actual; un replay de reserva creada antes de cancelación puede devolver confirmación histórica; Android refresca estado actual desde Backend, no resucita una reserva cancelada. Versionado general aumenta en mutaciones relevantes, comparar expectedVersion en comandos de edición/cancelación global; cambio de condiciones versionado independiente.

### 10.5 Alcance candidato y aceptación

11 operaciones de v0.2 preservadas como referencia. Propuesta mínima de **12 operaciones** en v0.3 (11 adaptadas + cancelación de salida). Reprogramación mediante dos comandos es una opción, no solución definitiva; consulta de operación y endpoints de verificación de ubicación/vehículo no quedan autorizados ni incorporados por esta propuesta. Los nombres nuevos de esquemas (Money, PickupPoint, VehiclePublic, DriverPublic, AcceptedConditions, CancelTripRequest/Result) son candidatos; conteo definitivo dependerá del YAML revisado. Dado additionalProperties=false, nuevos campos obligatorios rompen compatibilidad con clientes v0.2; coordinar DTO y versión de API antes de implementación. No sustituir YAML, no prometer compatibilidad automática.

Criterios adicionales candidatos, todos NOT_RUN y separados de REC-01..50:

| ID | Escenario | Resultado esperado |
|---|---|---|
| DELTA-01 | Precio 20 MXN entero / conversión | 2000 minor; total exacto por cantidad; no overflow |
| DELTA-02 | Coordenadas DEMO o ubicación sin procedencia | no se acepta como verificada |
| DELTA-03 | Cambio de condiciones entre pantalla y reserva | 409, sin mutación ni confirmación automática |
| DELTA-04 | Punto de encuentro no pertenece a salida | rechazo, no saldo alterado |
| DELTA-05 | Capacidad supera vehículo habilitado | rechazo aun si UI admite 6 |
| DELTA-06 | Cancelación pasajero antes/en límite UTC | antes permitida; en límite nueva cancelación no permitida; replay conserva resultado |
| DELTA-07 | Reserva concurrente con cancelación global | ningún Booking CONFIRMED residual en salida cancelada |
| DELTA-08 | Dos cancelaciones globales/reintentos y cancelación pasajero | saldo consistente, un solo evento lógico por reserva afectada |
| DELTA-09 | Fallo/reintento de aviso posterior a commit | reserva cancelada sigue cancelada; aviso durable recuperable |
| DELTA-10 | Reprogramación y fallo entre comandos | no traslado automático; estado parcial visible; nueva reserva voluntaria |
| DELTA-11 | Solapamiento simultáneo conductor o vehículo | máximo una asignación incompatible confirmada |
| DELTA-12 | Distintas publicaciones, recursos compatibles | se permiten salidas coincidentes |
| DELTA-13 | Commit incierto/reinicio/replay después de cancelación | misma intención, sin doble cargo de capacidad; refrescar estado actual |
| DELTA-14 | Clave expirada, estado incierto | no retry ciego; mecanismo seguro o intervención explícita |
| DELTA-15 | Cruce de cuenta, recurso o tipo en mapping | sin exposición ni fusión de identidades |
| DELTA-16 | Datos privados en vista antes/después de reserva | solo visibilidad autorizada; snapshot no filtra documentación |
| DELTA-17 | RequestEntity ACCEPTED legado y #11/#12 | sin importación automática, sin cambios ni doble descuento |
| DELTA-18 | Hora ambigua/inexistente, fecha o duración desconocida | no fabricar instante ni ventana; rechazo conforme a política |

### 10.6 Decisiones concretas para revisión y Gate SDD-1

Mark presenta conformidad con los principios ratificados y esta propuesta, no con ejecución no realizada. Ame debe confirmar mapping/DTO, campos obligatorios, presentación de condiciones y legado; Byron debe revisar serialización, cancelación, outbox, snapshot, replay y ventanas; DaRa debe decidir límites de precio/espera/recurrencia, política de privacidad/fuente de ubicación y vehículo, intervalos y margen, cancelación conductor y protocolo de reprogramación, retención de idempotencia y evidencia. El inventario se recibió, no solicitarlo de nuevo; quedan aclaraciones puntuales sobre fuentes autoritativas y políticas. Gate SDD-1 requiere delta acordado, YAML v0.3 versionado separado, revisión de todos los esquemas/operaciones/errores, validación estructural del nuevo candidato con ejemplos sintéticos, matriz REC histórica y nuevos criterios NOT_RUN, conformidad de los tres y dictamen explícito de DaRa. No se ejecuta implementación ni pruebas HTTP/MongoDB/Room para cerrar diseño documental. No push hasta confirmar automatizaciones Vercel/Azure y cero gasto; no merge, migración, modificación AAB ni despliegue. El PR Draft documental puede incluir pendientes. Esta propuesta no se ha incorporado a Git local, ni se ha creado una nueva rama, YAML o script de ejecución.

---

## 11. Consolidación Backend–Android–BYRON-001: revisión de sección 12 y requisitos posteriores

**Corte:** 29/11/2026. **Estado vigente:** B01–B08 ratificadas por DaRa; C01–C10 y P01–P06 en conciliación técnica. Conformidad conceptual favorable con observaciones de Ame y Byron; propuesta técnica condicionada de Backend. Esta sección actualiza los estados históricos de las secciones 1–10 sin cambiar sus textos, ni los contratos históricos. Gate SDD-1 NO APROBADO. No representa una nueva rama, commit ni autorización de implementación.

**Fuentes:** inventario `Rutitas_ANDROID006_Inventario_Consolidado_839-ES1.md` (auditoría estática de fragmentos, no prueba funcional); `PROPUESTA_RESOLUCION_Y_MATRIZ_DECISIONES_ACTUALIZADA.md`, sección 12; mensajes posteriores de Byron y Ame aportados por Mark; ratificaciones previas de DaRa; YAML original extraído de `Rutitas_BACKEND_RECURRENTE_05_v02_Candidato.zip`. Hash SHA-256 del YAML comprobado en esta ronda: `CC0E81B2CD231CD8311D0B73752F289FDF300EE662AA7CA232FE4746D3C6D61C`. No se ha modificado ese YAML.

### 11.1 Estado vigente y trazabilidad

| Tema | Estado vigente | Pendiente |
|---|---|---|
| B01 | Reserva directa ratificada; CONFIRMED única activa y CANCELLED terminal; intención local sin aprobación manual ni retención | Confirmación explícita de coordinación de exclusión E23/E26/E27 como operaciones del nuevo contrato; E24/E25 de solicitudes manuales quedan como referencias históricas, no nuevas rutas; política de coexistencia futura |
| B02/B03 | IDs independientes; unicidad de publicación e instante UTC ratificada | Mapping de recursos y serialización de intervalos; zona IANA del piloto candidata |
| B04/B05 | No sobreventa, unicidad activa, atomicidad e idempotencia durable ratificadas como principios | Mecanismos propuestos en 11.3 y 11.4; prueba aislada solo con autorización posterior |
| B06/B07 | Cancelación individual antes de salida, capacidad autorizada, condiciones no modificadas en silencio y datos de viaje ratificados | Política operativa y DTO finales |
| B08 | #11/#12 protegidas | Sin intervención ni migración |
| Inventario Android | Recibido y revisado; no solicitar nuevamente | Confirmar DTO y pantallas sobre el delta concreto |
| BYRON-001 | Sección 12 revisada favorablemente con observaciones; P01/P02/P03/P06 revisadas documentalmente | Conformidad técnica definitiva, no pruebas ejecutadas |
| R-30 | Evidencia previa: PR #13 abierto, Draft, sin merge; SHA 73c38dd57eecea088d1d30c3a9ce8f39d6c92e11; workflow #74, 3/3 jobs verificados previamente; 6/6 controles reportados por Ame | No equiparar conteos ni borrar observación histórica; no se reconsultó GitHub en esta ronda |

No renumerar R-01…R-30, D-1…D-9, B01…B08, C01…C10, REC-01…REC-50 ni DELTA-01…DELTA-18. No declarar discrepancias cerradas por inferencia. El anexo de Byron conserva su propia trazabilidad.

### 11.2 Alcance de operaciones: 13 propuestas, no definitivo

El YAML v0.2 contiene 11 operaciones HTTP (5 lecturas, 6 escrituras), 17 esquemas. `GET /published-routes` devuelve `PublishedRoutePage`, con `page`, `pageSize`, `scope=visible|mine`; no ofrece filtro por ID. Cada `PublishedRoute` contiene `publishedRouteId`, `catalogRouteId`, `origin`, `destination`, `recurring`, `days`, `departureLocalTime`, `timeZoneId`, `defaultCapacity`, `status`, `version`. No contiene los nuevos campos de viaje requeridos por C02/C03 ni restricciones de edición por campo. `PATCH /published-routes/{publishedRouteId}` existe en el candidato, pero no GET en ese path. La consulta de catálogo `/api/v1/routes/{id}` no es equivalente. La solicitud de Ame justifica considerar una consulta directa sin barrer páginas ni confundir publicación con salida.

| Operación bajo /api/v1 | Estado para v0.3 | Resultado candidato / regla |
|---|---|---|
| GET /published-routes | Adaptar | PublishedRoutePage con proyección autorizada |
| POST /published-routes | Adaptar | 201 PublishedRoute; defaults y fuentes verificadas |
| PATCH /published-routes/{publishedRouteId} | Adaptar | 200 PublishedRoute; expectedVersion; no alterar salidas ya materializadas |
| GET /published-routes/{publishedRouteId}/trips | Adaptar | TripPage con visibilidad y condiciones efectivas |
| POST /published-routes/{publishedRouteId}/trips | Adaptar | 201 TripInstance; control de versión de plantilla, ocurrencia y recursos |
| GET /trips/{tripInstanceId} | Adaptar | TripInstance; disponibilidad informativa |
| PATCH /trips/{tripInstanceId} | Adaptar | 200 TripInstance; versión, ocupación y condiciones |
| POST /trips/{tripInstanceId}/bookings | Adaptar | 201 Booking; seats, pickupPointId, acceptedConditionsVersion |
| GET /bookings/me | Adaptar | BookingPage; estado actual y snapshot autorizado |
| GET /trips/{tripInstanceId}/bookings | Adaptar | DriverBookingPage; solo titular autorizado |
| POST /bookings/{bookingId}/cancel | Adaptar | 204; transición y restitución única; replay previo autorizado |
| POST /trips/{tripInstanceId}/cancel | Nueva candidata C06 | 200 CancelTripResult; expectedVersion, reasonCode, idempotencia; éxito solo tras cancelación consistente |
| GET /published-routes/{publishedRouteId} | Nueva candidata, ampliación C02/C08 | 200 detalle de publicación con versión, datos efectivos de plantilla y restricciones autorizadas; no implica permiso de editar |

Propuesta de detalle: JWT obligatorio; ID opaco ResourceId; sin cuerpo ni clave idempotente; visibilidad de publicación pública autorizada y propia incluso inactiva según alcance vigente; 404 para recurso ausente/no visible, 403 para prohibición de rol cuando no revele recursos, 400/401/429/500/503 según contrato. Representar vista de edición autorizada para el titular, con reglas/acciones derivadas del servidor (nombres pendientes); nunca exponer datos privados en la vista general ni confiar en flags del cliente. Puede reutilizar esquema base o diferenciar proyección de propietario; no fijar esquema final sin revisión de Ame. Relectura tras conflicto obtiene versión vigente y no autoriza reenvío automático. La consulta directa no requiere crear un recurso nuevo.

Total propuesto: 13 (6 lecturas y 7 escrituras), todas JWT, todas escrituras con Idempotency-Key. No se añade una ruta de recuperación, ni un comando compuesto de reprogramación, ni una API de aprobación manual; si son necesarios, justificar y versionar de modo explícito antes de fijar alcance. Esta tabla no es YAML ni API activa.

### 11.3 P01/P02/P06: invariantes y secuencias candidatas

**Reserva directa:** la unidad transaccional incluye validación de actor/eligibilidad, estado y reloj de salida, versión de condiciones, punto de encuentro, cantidad positiva, ausencia de reserva activa y saldo suficiente; actualización condicional de la salida (saldo >= cantidad, no saldo > cantidad), creación de Booking CONFIRMED y snapshot inmutable, registro del resultado idempotente. Índice único parcial pasajero+salida para CONFIRMED y unicidad actor+clave; si cualquiera falla se aborta todo. La carrera de último asiento debe admitir exactamente una reserva cuando solo queda uno. No afirmar que una lectura previa o una transacción Room protegen concurrencia entre dispositivos. Todas las mutaciones relevantes comparten escritura sobre la salida y se revalidan al reintentar. Elegibilidad mutable requiere coordinar versiones/guardas de autoridad para no aceptar autorizaciones revocadas concurrentemente. Viabilidad MongoDB real, topología, índices y driver pendientes; no se autoriza fallback sin atomicidad.

**P01:** intervalo UTC semiabierto [inicio, fin) por salida concreta; conflicto si inicioA < finB y inicioB < finA para conductor o vehículo compartido. Inicio/fin consideran duración operativa, espera y márgenes ratificados, sin convertir llegada DEMO +30 min en dato válido. Una publicación no reserva recursos por sí misma. Usar guardas por conductor/vehículo con escritura en transacción, orden determinista y relectura tras conflicto, no solo lectura de rangos (write skew). Si no se puede acreditar duración/ventana o autorización, no habilitar salida conectada. Márgenes y origen de duración: DaRa; garantías de serialización e índices: Mark/Byron, con Seguridad cuando corresponda.

**P02:** cancelar reserva individual únicamente por titular y antes de departureAtUtc según reloj del servidor; si ya existe resultado previo autorizado, replay no vuelve a mutar. Para cancelar salida completa, validar titularidad, estado, versión y política de reloj, compartir escritura de serialización con alta/cancelación individual, cancelar salida y todas sus confirmadas, recomputar saldo a partir de transiciones verificadas una sola vez, liberar asignación operativa, preservar historial/snapshots y registrar avisos durables junto con el resultado. No liberar dos veces ni permitir nuevas reservas en salida CANCELLED. `bookingEnabled=false` aunque saldo contable sea positivo. Respuesta candidata CancelTripResult incluye ID, estado, versión, instante, cantidad de reservas afectadas y cantidad de avisos registrados (sin identidades ajenas). No presentar registro como entrega: distinguir evento durable, intento de envío y evidencia de entrega según futura política; no afirmar exactamente una entrega externa. No se introduce proveedor ni servicio real. Si el conjunto no cabe de forma acotada en una transacción, diseñar protocolo explícito y estados intermedios antes de aprobar; no devolver cancelación definitiva con mutaciones parciales. Límite temporal del conductor, motivos y canal de aviso requieren decisión DaRa.

**P06:** propuesta preferida para la revisión: cancelar la original de modo definitivo y recuperar resultado antes de crear la nueva; mostrar al conductor el riesgo de que la nueva creación falle, exigir confirmación explícita antes de cancelar. Crear nueva salida con otra identidad y condiciones, vínculo opcional replacesTripInstanceId autorizado y verificado, no transferir reservas ni reactivar original. Validar nueva ocurrencia/recursos antes de cancelar cuando sea posible, sin garantizar disponibilidad futura. Si cancelación incierta, no avanzar a crear hasta reconciliar; si cancelada y creación falla, mostrar original cancelada y reemplazo pendiente/no creado, conservar intención de creación con su propia clave, recuperar/reintentar según P03. Si creación confirmada, informar nueva salida y solicitar reserva voluntaria. No prometer reprogramación atómica; orden y vínculo requieren ratificación. Misma publicación/instante sigue siendo único incluso para historial cancelado bajo propuesta vigente; no reciclar ID ni inventar hora para eludirlo. Si se exige misma hora, definir otra política antes de aprobar. No implementar compensación automática que reactive reservas.

### 11.4 P03: contrato de recuperación propuesto

Evitar marcador PROCESSING persistido fuera de la transacción para operaciones síncronas si no es indispensable. Registro único por cuenta/clave en ámbito del servicio (no por ruta solamente), fingerprint canónico de método, versión de contrato, path/ID, payload normalizado, versión de recurso/condiciones. Misma clave y distinto contenido/recurso: 409 IDEMPOTENCY_KEY_REUSED. Autenticación, autorización vigente y pertenencia antes del replay; no recuperar datos para otra cuenta ni tras revocación que impida acceso. El registro terminal conserva resultado original (HTTP, cuerpo mínimo autorizado, referencia de recurso, timestamp), en la misma transacción que la mutación. Errores terminales de dominio deben tener decisión durable si se requiere replay determinista; resolver carreras sobre la misma clave, no publicar rechazo mientras otro intento puede confirmar. Errores transitorios no son resultado de negocio. Reintento acotado de commit incierto según driver, reconciliación con lectura autoritativa durable; si no hay resultado concluyente no inferir aborto por ausencia de registro ni lista de reservas. La reserva puede haber sido cancelada después de la creación; replay histórico no resucita el estado actual.

| Caso | HTTP / significado candidato | Comportamiento cliente |
|---|---|---|
| Resultado terminal registrado | Mismo resultado original autorizado (201/200/204 o error terminal aplicable) | Resolver intención, asociar IDs verificados, refrescar recurso/estado vigente |
| Operación en curso o no concluyente | 409 OPERATION_IN_PROGRESS o 503 temporal según v0.2; Retry-After candidato, no definitivo | RESULT_UNKNOWN; reintento acotado con misma clave y payload cuando permitido |
| Timeout, 500/503 ambiguo, desconexión | Sin confirmación autoritativa | Conservar intención/clave; no marcar CONFIRMED ni rechazo ni enviar nueva intención |
| Conflicto de versión definitivo | 409 VERSION_CONFLICT; CONDITIONS_CHANGED es código nuevo candidato | Resolver intento anterior primero; recuperar condiciones y versión; confirmar cambios; nueva clave solo para nueva intención |
| Clave y payload distintos | 409 IDEMPOTENCY_KEY_REUSED | Detener; no sustituir automáticamente ni deducir resultado del intento original |
| Retención vencida comprobada | 409 IDEMPOTENCY_KEY_EXPIRED, nuevo código candidato, no implica que nunca se ejecutó | No repetir mutación; consultar estado autorizado y reconciliar con evidencia positiva o procedimiento explícito |
| Clave desconocida tras pérdida de evidencia | No tratar como automáticamente nueva si la intención es incierta | Bloquear reenvío automático fuera de ventana segura; conservar RESULT_UNKNOWN hasta resolución |
| 401 / cambio de cuenta | Reautenticación o aislamiento | Recuperar solo con misma cuenta autorizada; no reutilizar clave bajo otra identidad |

**Retención:** proponer dos horizontes explícitos: ventana R de recuperación de respuesta y ventana D de protección frente a duplicados. D no debe ser menor que R ni que la máxima ventana de reenvío admitida. Durante D, registro mínimo/tombstone autenticado por actor+clave/fingerprint impide tratar operación conocida como nueva; puede conservar referencia autorizada y estado terminal mínimo conforme a privacidad. No fijar R/D numéricos sin ratificación de DaRa y revisión Seguridad/DELETE-001. La mera purga TTL de respuesta/tombstone no permite reconocer claves antiguas arbitrarias: antes de aprobar una eliminación completa, definir cómo el servidor rechazará claves vencidas (p.ej. vigencia comprobable por servidor de la intención, o protección durable mientras exista riesgo de reenvío); no confiar solo en timestamp enviado por cliente. No introducir retención indefinida de PII. Sin mecanismo seguro y política acordada de purga/recuperación, P03 sigue bloqueante. No se presume TTL de 24 h.

**PROCESSING:** si un diseño posterior requiere registro intermedio, especificar propietario temporal, lease, fencing token validado dentro de la transacción de negocio, recuperación del resultado antes de tomar control y protección contra ejecutor antiguo. Vencimiento de lease por sí solo no prueba que no hubo commit. Requiere revisión específica antes de usarlo.

**Consulta adicional:** priorizar replay autenticado dentro de R; debe ser posible recuperar todas las mutaciones con la misma intención original, incluso cuando el cliente no recibió ID del recurso. Fuera de R, la consulta de reservas/publicaciones/salidas puede ayudar pero ausencia o coincidencia por fecha/saldo no prueba resultado original. Evaluar consulta autenticada del resultado por identidad de intención si replay+tombstone no satisfacen el caso; no se define endpoint ni se incrementa el conteo a 14. El candidato debe especificar una vía segura de reconciliación o intervención autorizada, sin crear otra reserva en incertidumbre. No incluir clave en URL ni logs. PENDING_SYNC/RESULT_UNKNOWN son locales; OPERATION_IN_PROGRESS es señal de operación, no estado de Booking.

### 11.5 DTO, snapshot y privacidad

Conservar correspondencia de los 17 esquemas en sección 10; el delta siguiente concreta los requisitos expresados por Ame sin inventar campos reales. `TripInstance` necesita `tripInstanceId`, `publishedRouteId`, fecha civil/hora/zona IANA/UTC, capacidad y disponibilidad, versión general y versión de condiciones, precio por asiento MXN en entero, turno/tipo, origen/destino y puntos de encuentro verificados, vehículo autorizado y perfil mínimo del conductor. Llegada estimada opcional si fuente confiable. `CreateBookingRequest` candidato: seats, pickupPointId, acceptedConditionsVersion; el actor proviene de JWT, nunca del cuerpo. `AcceptedConditions` conserva versión aceptada, precio unitario, moneda, cantidad, total calculado exacto, fecha/hora, recorrido, punto elegido, vehículo y datos públicos necesarios, instante servidor; no almacena documentos/placas completas ni datos privados innecesarios. Versionar condiciones independientemente del saldo; un cambio de precio/horario/recorrido/encuentro/vehículo u otra condición material exige aceptación nueva, no reescritura del snapshot. Al editar capacidad, la versión general cambia; definir si también cambia la versión de condiciones cuando afecte oferta material. El importe en pesos de UI se convierte exactamente a centavos; 1..999 MXN, 1..6 asientos y 5/10/15/20 minutos observados no son límites de negocio aprobados. La capacidad máxima proviene de asientos autorizados del vehículo. No inventar calificaciones, coordenadas, precios, horarios, identidad o autorización desde DEMO. Conservar mapping local por entorno/cuenta/tipo de recurso y unicidad inversa, sin cast Long→String. Route de catálogo, RideOffer histórico, PublishedRoute y TripInstance no son equivalentes por nombre. E23/E26/E27 históricos no se incorporan; no convertir ACCEPTED en Booking ni descontar de nuevo. La UI muestra condiciones materiales antes de aceptar; visibilidad de ubicaciones privadas requiere política explícita o exclusión de esos puntos del flujo. Definir acceso al snapshot tras cancelación, notificaciones y eliminación de cuenta antes del cierre de privacidad.

### 11.6 Decisiones puntuales que deben responderse (no pedir otra conformidad genérica)

| Responsable | Decisión requerida para consolidar candidato |
|---|---|
| DaRa | Confirmar exclusión de aprobación manual en nuevo contrato; aceptar/evaluar GET de detalle como segunda operación nueva; intervalos y márgenes, duración autorizada, límite cancelación conductor, orden de reprogramación, retención R/D y purga, límites precio/espera/recurrencia, fuentes autorizadas y privacidad. No ratificar por silencio. |
| Byron | Revisar unidad transaccional y guardas; ausencia de PROCESSING independiente; carreras de commit/replay/expiración, tombstone y condición de rechazo de claves purgadas; cancelación global acotada y reprogramación con fallos parciales. Identificar discrepancias concretas restantes, no declarar prueba ejecutada. |
| Ame | Revisar detalle individual de publicación y proyección de propietario, campos/versiones/restricciones de edición, DTO de condiciones y cancelaciones, representación de reemplazo pendiente y conducta ante expiración. No solicitar inventario completo nuevamente. |
| Mark | Consolidar delta final y generar YAML separado v0.3 tras las revisiones; documentar diferencias incompatibles y validar estructura/ejemplos sintéticos del nuevo candidato. Coordinar Seguridad sobre autorización, retención y DELETE-001. |

### 11.7 Evidencia, criterios y puertas

No se ejecutan nuevas pruebas. 50 REC originales NOT_RUN; 18 DELTA NOT_RUN; 36 casos BYRON-001 planeados/no ejecutados. No sumar como conjunto de casos únicos: posible solapamiento. Los nuevos requisitos de detalle y recuperación deben trazarse a DELTA-13/14 (replay, expiración), DELTA-15/16 (aislamiento/privacidad), REC de consulta/versión y criterios de aceptación por definir para GET de detalle (propietario inactivo, ajeno no visible, datos y versión actuales, no mutación, acceso cruzado); estos últimos no se contabilizan como casos formalizados. Revisión de P01/P02/P06 trazada a DELTA-07…12/18. La validación documental previa 11/17, 45 ejemplos y validador integral corresponde exclusivamente a v0.2. No confundir CI Android histórico con pruebas REC o BYRON.

Gate SDD-1: delta y políticas acordados, contrato candidato versionado sin sustituir v0.2, errores y DTO inequívocos, criterios trazables sin ejecución ficticia, conformidad técnica específica de Mark/Ame/Byron y decisión explícita de DaRa. Validación funcional futura necesita autorización diferenciada. Publicación Backend condicionada a confirmar automatizaciones externas Vercel/Azure y presupuesto, en la misma rama `feature/backend-recurring-bookings-contract`. Último HEAD local comunicado `918bf39024be2adad63907e66eb3ebf3050b3216`; esta copia de revisión no ha sido aplicada al worktree. No se crea nuevo commit, push, PR, código, YAML v0.3, índice real, migración Room 6→7, cambio AAB, infraestructura ni despliegue. Presupuesto adicional autorizado $0 MXN. Las reservas #11/#12 se conservan sin tocar. PR Android #13 debe continuar Draft. Gate SDD-1 NO APROBADO.

---

## 12. Ratificación de políticas MVP y evaluación experimental autorizada — 30/11/2026

**Vigencia:** las decisiones de negocio DEC-01…DEC-10 de DaRa prevalecen sobre las propuestas y los estados históricos de las secciones 1–11. No modifican los bytes de OpenAPI v0.2. Se mantienen B01–B08 ratificadas; C01–C10 se concretan mediante estas políticas, sin aprobar aún el mecanismo técnico ni el YAML v0.3. El alcance base de 13 operaciones candidatas está ratificado para conciliación; cualquier operación adicional requiere decisión explícita. Gate SDD-1 NO APROBADO. Esta es una copia de revisión de la misma matriz, no un nuevo incremento Git.

**Fuentes:** mensaje de DaRa con diez decisiones recibido el 30/11/2026; dictamen técnico Android favorable con observaciones y dictamen BYRON-001 favorable condicionado; sección 11 de esta matriz; inventario Android 839-ES.1 (estático); sección 12 de la propuesta auxiliar BYRON-001; verificación independiente previa del PR Android #13; OpenAPI v0.2 y matriz REC dentro de `Rutitas_BACKEND_RECURRENTE_05_v02_Candidato.zip`. Se conserva la trazabilidad de los documentos de origen. Las etiquetas DEC-01…DEC-10 de esta sección no sustituyen los IDs B, C, P, R, D, REC ni DELTA existentes.

### 12.1 Decisiones ratificadas y alcance exacto

| ID | Regla de negocio ratificada por coordinación | Impacto y concreción técnica aún candidata |
|---|---|---|
| DEC-01 | Duración operativa 5–240 min; margen mínimo 15 min entre viajes de mismo conductor O vehículo. Fechas estructuradas, zona IANA y UTC; Backend autoridad. | B03/C03/C09/P01. Intervalo y guardas transaccionales; fuente autorizada de duración, tratamiento de espera y horario ambiguo. |
| DEC-02 | Pasajero cancela antes de salida; conductor cancela salida completa antes de inicio, incluidas activas; bloquea nuevas, restitución única, motivo/instante, estado consultable e historial. Incidencias posteriores fuera de este flujo. Sin penalizaciones, cobros ni reembolsos automatizados. | B06/C05/C06/P02. Semántica de reloj, respuesta, outbox, límite transaccional y protocolo de excepción. |
| DEC-03 | Resultados recuperables 7 días; marcadores mínimos al menos 30 días; identidad/operación/recurso/contenido vinculados; rechazo de reuso incompatible y de claves antiguas incluso tras purga; sin credenciales; RESULT_UNKNOWN no genera nueva clave. | B05/C08/P03. Vigencia verificable por servidor, emisión, fingerprint, persistencia, replay y reconciliación, seguridad/DELETE-001. |
| DEC-04 | Capacidad 1–4 pasajeros sin conductor y <= asientos disponibles/autorizados de vehículo; precio 0–100 MXN/asiento; espera máxima 10 min; reservas hasta 30 días; horizonte recurrente 30 días; lunes a domingo; cierre nuevas reservas 10 min antes de salida. Espera no retiene asientos; precio informativo, sin pagos ni datos bancarios. | B03/B04/B06/B07/C02/C03/C04/P04. Esquemas, unidades menores, límites de reloj, generación, elegibilidad. |
| DEC-05 | Antes de confirmar: perfil mínimo conductor, características generales vehículo, ruta/horario/precio/disponibilidad y encuentros públicos autorizados. Tras confirmar: datos adicionales estrictamente necesarios, matrícula cuando corresponda. Conductor: mínimo de pasajeros de salidas propias. No teléfonos/correos personales/domicilios/documentos/ubicación en tiempo real públicos. Filtro servidor por identidad/rol/propiedad/estado. | C01/C04/C10/P05. Proyecciones separadas, fuente autorizada, vigencia de acceso, no incluir matrícula en vistas públicas ni snapshot público. |
| DEC-06 | Sin activas se puede editar bajo versión, disponibilidad y compatibilidad; con activas no cambiar condiciones aceptadas en silencio. Preparar sustituta sin reservas, validar, cancelar original y activas, verificar resultado definitivo, habilitar sustituta, nueva reserva voluntaria. Reconciliar incertidumbre antes de avanzar; no traslado. | C04/C06/C07/P06. Estados de preparación/activación, vínculo, guardas, claves por comando, recuperación y unicidad. Sustituye el orden cancelar-crear de 11.3. |
| DEC-07 | Excluir E23/E26/E27 del flujo conectado, conservar nombres y trazabilidad histórica sin presentarlos como implementados. | B01, BYRON-001 R-22…R-30. Ver 12.3. |
| DEC-08 | Booking candidato CONFIRMED/CANCELLED; solo CONFIRMED consume; PENDING_SYNC/RESULT_UNKNOWN locales; SeatRequest separado; sin retención ni aprobación manual. | B01/B04/B05. No convertir estados Room en remotos; operación PROCESSING no es Booking. |
| DEC-09 | Autoriza evaluación experimental aislada: MongoDB local/Testcontainers o equivalente, replica set local cuando necesario, exclusivamente sintético; sin Atlas productivo, Azure, recursos externos, endpoints, bases reales. Competencia último asiento, duplicados, cancelaciones simultáneas, incertidumbre, reintentos, interrupciones y versiones. | Pruebas EXP propuestas en 12.9, independientes de aceptación. No presupone ejecución ni viabilidad Atlas. |
| DEC-10 | Consolidar matriz BACKEND-RECURRENT, ANDROID-006 y BYRON-001; no redundancia; v0.2 intacto, v0.3 candidato; tres líneas base NOT_RUN, #11/#12 intactas, Gate pendiente; dictamen conjunto antes de solicitar cierre. | Este anexo; no se genera YAML ni commit aún; revisión y evidencia específicas. |

### 12.2 Actualización de estados y evidencia

- Ame: **CONFORMIDAD TÉCNICA ANDROID FAVORABLE CON OBSERVACIONES**; justifica GET individual y POST cancelación global; falta revisar DTO, errores, recuperación y transiciones de acuerdo con DEC-01…10. Byron: favorable a conciliación técnica, condicionado a evidencia de atomicidad, expiración, recuperación, límites y políticas. No hay dictamen final conjunto todavía. La decisión de DaRa ratifica política y evaluación aislada, no mecanismos ni Gate.
- ANDROID-006 PR #13: **MERGED** (documental). Verificación GitHub anterior: `closed`, `merged=true`, `draft=false`, head `73c38dd57eecea088d1d30c3a9ce8f39d6c92e11`, merge `1b75eefb84f4e3fc30364ee848c10d5bc8abfd06`, 29/11/2026 23:21:06 UTC (17:21:06 hora de México), 3 archivos, 2 commits, 501 adiciones, 0 eliminaciones. URL https://github.com/rutitasrutitas-eng/Rutitas_App/pull/13. Actualiza R-30 de BYRON-001 sin borrar su estado Draft histórico. El workflow #74 previo al merge tuvo 3/3 jobs exitosos verificados; Ame reportó 6/6 controles. Coordinación reportó CI posterior al merge 3/3; la consulta independiente por SHA de integración anterior no devolvió runs, por lo que no se certifica ese CI independientemente. No se hizo nueva consulta GitHub en este corte. El merge documental no autoriza código, Room ni release.
- Base Backend local comunicada: `918bf39024be2adad63907e66eb3ebf3050b3216`; rama `feature/backend-recurring-bookings-contract`. Esta copia no ha sido aplicada al repositorio. Publicación de Backend sigue sujeta a constancia de automatizaciones Vercel/Azure y presupuesto; DEC-09 no elimina esas condiciones. No se han hecho commits ni nuevos merges.
- OpenAPI v0.2 comprobado directamente en el ZIP REC-05: 11 operaciones, 17 esquemas, versión `0.2.0-candidate`, SHA-256 `CC0E81B2CD231CD8311D0B73752F289FDF300EE662AA7CA232FE4746D3C6D61C`. No se revalida el contrato completo ni se infiere una nueva aprobación.

### 12.3 Exclusión y vocabulario canónico

Denominaciones exactas según las secciones 4.11, 4.12 y 4.13 del documento auxiliar `PROPUESTA_RESOLUCION_Y_MATRIZ_DECISIONES.md` y spec 007 histórica:

| ID | Denominación | Justificación / relación con nuevo flujo |
|---|---|---|
| E23 | Solicitar asiento | Solicitud manual previa a confirmación; excluida como operación conectada. El requisito de obtener plaza se satisface por reserva directa `POST /trips/{tripInstanceId}/bookings`, no por un endpoint de solicitud pendiente. |
| E26 | Aceptar solicitud | Decisión manual de conductor sobre solicitud pendiente; excluida porque Backend confirma directamente bajo reglas de elegibilidad, saldo y unicidad. No reutilizar ACCEPTED para Booking remoto. |
| E27 | Rechazar solicitud | Decisión manual sobre solicitud; excluida; el rechazo de reserva conectada es resultado de validación Backend, no una nueva operación del conductor. |

E24/E25, consultas de solicitudes manuales, no figuran en las 13 operaciones ratificadas; se mantienen referencias históricas, sin declarar una nueva exclusión explícita que DaRa no haya emitido. E28/E29 conservan trazabilidad funcional a cancelación individual y consulta propia, con semántica actualizada, no identidad automática de rutas/DTO. No renumerar los 36 casos BYRON: identificar en revisión futura cuáles requieren una adaptación por el cambio de flujo; no cambiar sus estados ni contarlos como ejecutados.

`RequestEntity` y `BookingEntity` Room son legado local; `SeatRequest` es intención local durable, no cupo retenido; `Booking` remoto usa CONFIRMED y CANCELLED. `RouteTemplate` / catálogo (`catalogRouteId`) no es publicación; `RideOffer` histórico no equivale automáticamente a `PublishedRoute` ni `TripInstance`; `tripInstanceId` es identidad canónica de salida. Mapping (entorno, cuenta, tipo, Long local) ↔ String remoto opaco y unicidad inversa; no fabricar mapping, estados, fechas o disponibilidad para #11/#12. Se conserva la revisión estática de `acceptRequest()` sin inserción de BookingEntity; no reimportar ni descontar dos veces. No se ejecuta migración.

### 12.4 Delta de DTO y reglas exactas propuestas para v0.3

| Componente / campo candidato | Regla de contrato derivada o propuesta | Estado |
|---|---|---|
| `capacity`, `defaultCapacity`, `seats` | Entero 1..4; `capacity <= enabledPassengerSeats` verificado por servidor; `seats <= availableSeats`; capacidad no inferior a ocupación. `availableSeats` 0..capacity, no enviada como autoridad cliente. | Límites ratificados; nombres y errores candidatos. |
| `Money.amountMinor`, `currency` | Entero 0..10000 por asiento; MXN const. Total servidor = cantidad * precio unitario (0..40000 para 4 plazas). Sin cobros. No mantener price>0 de UI como regla remota. | Precio cero permitido; conversión exacta pesos a centavos. |
| `operationalDurationMinutes` | Entero 5..240, fuente autorizada; no usar llegada DEMO. `estimatedArrivalAtUtc` opcional y separado. | Nombre candidato; fuente y semántica respecto a espera pendientes. |
| `waitMinutes` | Entero 0..10 propuesto; DaRa fijó solo máximo 10, mínimo 0 es propuesta de no espera y requiere confirmación; no retiene cupo. | Evitar asumir opciones UI 5/10/15/20. |
| `days` / `recurring` | MON..SUN sin duplicados; propuesta nonempty si recurrente, patrón no recurrente sin días a ratificar; horizonte máximo 30 días, sin generar salidas automáticamente en esta etapa. | Domingo autorizado; calendario/algoritmo de generación candidato. |
| `departureAtUtc`, `serviceDate`, `departureLocalTime`, `timeZoneId` | UTC generado/validado por Backend desde fecha civil, HH:mm e IANA; evitar instantes ambiguos o inexistentes. Propuesta piloto America/Mexico_City conserva v0.2; política de zonas permitidas pendiente. | No etiquetas "Hoy" ni reloj Android. |
| `bookingEnabled` | Derivado: salida habilitada SCHEDULED, elegible, saldo >0, condiciones verificadas y `now < departureAtUtc - 10 min`, dentro de horizonte. Propuesta límite superior inclusivo 30 días exactos UTC para reservar; recurrencia 30 días civiles desde fecha local según IANA, definir inclusión de día inicial con DaRa. | Cierre a igualdad T-10 min; criterio superior y calendario aún candidatos. |
| `version`, `conditionsVersion` | General cambia con mutaciones, incluida disponibilidad; condiciones cambia con horario, precio, vehículo, punto, ruta y otros cambios materiales; no incrementar solo por consumo de saldo. `CreateBookingRequest {seats,pickupPointId,acceptedConditionsVersion}`; compare y descuento atómicos. | Aceptado conceptualmente; catálogo exacto de cambios/versiones pendiente. |
| `AcceptedConditions` | Snapshot inmutable de versión aceptada, hora, ruta, punto, precio, moneda, cantidad y total, vehículo/perfil público mínimo, fecha servidor. No conservar matrícula completa ni documentos como parte del snapshot público. | Retención y acceso poscancelación/DELETE-001 pendientes. |
| `Location`, `PickupPoint`, `VehiclePublic`, `DriverPublic` | Ubicación/encuentro verificados, IDs estables, orden explícito; conductor/vehículo elegibles de fuente remota. Mostrar condiciones suficientes antes de aceptar. | No GeoPlaces DEMO ni datos falsos; fuentes verificadas pendientes. |
| `PublishedRoute` detalle | GET con proyección visible autenticada y proyección propietaria autorizada: versión, defaults, campos editables/restricciones calculadas por Backend (nombres finales pendientes), no incluir secretos, ni modificar salidas materializadas con PATCH de publicación. | Operación ratificada candidata; confirmar forma del DTO y catálogo de restricciones. |

Privacidad DEC-05: separar DTO de catálogo/listado, propietario, reserva propia confirmada y conductor titular. Datos de identificación de vehículo adicionales, incluida matrícula cuando corresponda, se obtienen mediante consulta autorizada ligada a reserva CONFIRMED, no en respuesta pública. Si cancelada, revocar acceso a esos datos adicionales salvo política específica aprobada; conservar snapshot mínimo histórico, no credenciales. No depender de ocultamiento UI. No compartir contactos ni ubicaciones privadas. Revisar si operaciones de reserva propia existentes cubren proyección posconfirmación; no sumar rutas por inferencia. Seguridad y DaRa deben definir exactamente cuándo y cuánto mostrar matrícula, campos mínimos pasajero, retención, eliminación de cuenta, y fuentes de elegibilidad.

### 12.5 P01/P02: intervalos, atomicidad y cancelación

**Intervalo candidato:** `start=departureAtUtc`, `end=start+operationalDurationMinutes`; duración representa ventana operativa completa incluida espera cuando corresponda (si no, integrar espera en duración; no sumar dos veces; confirmar definición). Aplicar margen una sola vez entre consecutivos: incompatibles si `startA < endB + 15 min` y `startB < endA + 15 min` para conductor O vehículo igual. Equivalente a intervalos semiabiertos `[start,end+15min)` para comparación. Si B empieza exactamente 15 minutos tras terminar A, es compatible; 14:59 no. No exigir 30 minutos por margen en ambos lados. Comparar UTC incluso cambio de día/zona. Publicación no ocupa por sí sola. Propuesta de guardas por recursos `(tipo,id)` escritas en orden determinista dentro de la misma transacción que consulta solapamientos y muta asignación; incluir recursos anteriores/nuevos en cambios, validar elegibilidad concurrente. Índice único de ocurrencia `(publishedRouteId,departureAtUtc)` separado; no basta para conflictos entre publicaciones. Tratamiento de sustitutas preparadas en 12.7. Si no se acredita ventana/eligibilidad, no habilitar reserva.

**Reserva directa candidata:** autenticar y autorizar actor; resolver clave antes de nueva mutación (ver 12.6); en transacción con lectura consistente y escritura durable propuesta, validar estado, elegibilidad, ventana de reserva, `acceptedConditionsVersion`, punto, cantidad y saldo; actualizar salida condicional (`availableSeats >= seats`, estado/versiones vigentes) y comprobar exactamente una modificación; insertar Booking CONFIRMED con snapshot; persistir resultado original y correlación mínima de intención en la misma unidad. Índice único parcial `(passengerId,tripInstanceId)` solo CONFIRMED; unicidad de clave por actor/namespace global (mismo actor no puede reutilizar clave en otra operación/recurso). Si falla una parte, abortar sin efecto parcial. Al reintentar, revalidar estado, reloj y guardas; no confirmar ante timeout. Considerar carrera de revocación de elegibilidad con versionado/guardas de fuente de autoridad. Diseño experimental, no implementación.

**Cancelación individual:** solo titular y antes de salida, incluso después del cierre de nuevas reservas; transición condicional CONFIRMED→CANCELLED, restituir exactamente una vez, conservar snapshot e historial. El replay previamente autorizado no vuelve a mutar incluso después de la frontera temporal. Carrera con cancelación global: misma escritura de serialización sobre salida. Incidencias posteriores fuera de alcance, no bypass de horario.

**Cancelación completa:** candidato POST `/trips/{tripInstanceId}/cancel`, titular autorizado, clave idempotente, `expectedVersion`, `reasonCode`; antes de departureAtUtc. Una transacción: cerrar salida SCHEDULED→CANCELLED, cancelar todas las activas verificadas, restituir saldo por transición única, preservar historia/snapshots, liberar asignación operativa, registrar resultado idempotente y un evento durable por reserva afectada. Respuesta definitiva candidata 200 con estado, versión, motivo/instante, cantidad afectada y avisos registrados; nunca PII ajena ni promesa de entrega. Disponibilidad contable no habilita venta si CANCELLED. Sin avisos externos reales. Eventos con ID estable, registro/entrega diferenciados y consumidor futuro deduplicado; canal y entrega no ratificados. La capacidad máxima 4 y cantidad positiva limitan a <=4 reservas activas por salida válida; no iterar todas las canceladas históricas. Probar integridad y acotamiento (incluida carga de snapshots/eventos, tiempo y tamaño), no afirmar viabilidad por número de documentos solamente. Si se detectan >4 activas, saldo inconsistente o límite excedido, propuesta MVP fail closed: abortar y bloquear operación/reservabilidad mediante procedimiento de cuarentena autorizado y separado, no declarar éxito parcial. No introducir cancelación por lotes al flujo ordinario; si se exige manejar datos fuera de invariantes, diseñar explícitamente protocolo recuperable con bloqueo inicial, estado intermedio, lotes idempotentes y finalización verificada bajo autorización adicional, sin liberar duplicado ni reabrir ventas. No diseñar fallback eventual como equivalente a atomicidad. Política de incidencias y cuarentena pendiente.

### 12.6 P03: expiración verificable y recuperación, propuesta para evaluación

**Política ratificada:** resultado recuperable 7 días, marcador mínimo >=30 días, impedir reejecución de claves antiguas tras borrar marcador. Plazos calculados por servidor; propuesta contar 7 días desde resultado terminal y 30 desde aceptación inicial o resultado terminal (lo que resulte más tarde), confirmar origen exacto y tratamiento de procesos inciertos; no purgar operaciones aún irresueltas. No aceptar timestamps cliente como prueba. Separar vigencia de admisión de nueva mutación, recuperación de resultado y retención de marcador. Una clave aleatoria arbitraria creada por Android + TTL no basta: tras purga el servidor no distingue clave antigua de nueva.

**Mecanismo candidato para Mark/Byron/Seguridad:** intención autenticada con credencial de idempotencia emitida y autenticada por servidor, nonce aleatorio, versión de formato, key-id, actor/entorno, operación/recurso o alcance de colección en alta, issuedAt/expiresAt verificados por firma o MAC y reloj servidor. No usarla como autorización JWT; verificar JWT y titularidad por separado. La clave vincula fingerprint canónico de método/versión de contrato/recurso/payload/expectedVersion/acceptedConditionsVersion en primer uso, sin cambiarlo en reintentos. Propuesta admisión de nuevas mutaciones solo dentro de vigencia de emisión acotada (valor a ratificar, no superior a la protección segura); fuera de ella, nunca ejecutar una nueva mutación. Mientras resultado recuperable, autorizar replay aunque vigencia de admisión haya terminado. Mientras marcador exista, impedir ejecución duplicada; consultar marcador mínimo con resultado terminal/referencia autorizada si existe. Tras purga total, credencial antigua inválida o expirada debe seguir rechazándose; claves de firma retiradas o desconocidas se rechazan por defecto, no se reinterpretan como formato nuevo. Rotación y retención de material de verificación requieren política segura; no confiar en timestamp sin autenticación ni permitir formatos alternativos que eludan caducidad. No almacenar JWT, contraseñas ni credenciales en registros; almacenar huella/identificador de clave, metadatos mínimos y resultado autorizado. No registrar valores de claves en URL/logs. Los detalles de formato, emisión, algoritmo, almacenamiento y límites deben revisarse; no hay firma implementada. No introducir llamadas a proveedores externos.

**Dependencia contractual real:** la emisión de una clave verificable por servidor requiere un mecanismo que aún no existe en v0.2. Evaluar si puede suministrarse mediante lecturas autenticadas ya contempladas (proyección/encabezado candidato, sin mutation de negocio) para todas las siete escrituras v0.3, incluyendo altas sin ID y recuperación de primera emisión. No presumir que basta ni modificar GET silenciosamente. Una alternativa es un endpoint dedicado de emisión/consulta, pero sería cambio de alcance y exige justificación y ratificación adicional de DaRa. Mantener las 13 operaciones como alcance base; si no se demuestra solución completa bajo ese alcance, marcar C08 bloqueante. Formato v0.2 de Idempotency-Key no se modifica, candidato v0.3 debe documentar incompatibilidad. Android puede persistir intención local offline sin clave de servidor aún; obtenerla y persistirla antes de primer envío, jamás reemplazar clave de operación incierta automáticamente.

**Recuperación candidata por fases:**

| Situación | Resultado del servidor y acción Android (propuesta) |
|---|---|
| Resultado terminal durable dentro de 7 días | Autorización vigente, verificar huella; replay exacto de resultado de negocio autorizado, refrescar recurso actual (no resucitar cancelada). |
| Resultado incierto / transacción aún en curso | Mantener RESULT_UNKNOWN, misma intención/clave; 409 OPERATION_IN_PROGRESS o 503 según semántica, Retry-After candidato, reintentos acotados solo con protocolo permitido; no deducir aborto por ausencia. |
| Commit ambiguo | Resolver commit conforme a driver (reintento del commit de la misma transacción cuando corresponda), consultar evidencia durable; no repetir con nueva clave. Si sigue incierto, mantener estado, no declarar rechazo terminal. |
| Resultado purgado, marcador aún vigente | No ejecutar; devolver señal de resultado expirado y referencia/estado terminal mínimo si autorizado y conservado; reconciliar con recurso actual. |
| Marcador purgado o clave vencida sin evidencia | Rechazar nueva ejecución por caducidad verificable; `IDEMPOTENCY_KEY_EXPIRED` candidato no significa que nunca ocurrió. Recuperar solo evidencia positiva autorizada mediante correlación durable de negocio si disponible, o procedimiento explícito de reconciliación/intervención; mantener RESULT_UNKNOWN si no hay certeza. |
| Misma clave con distinto payload/recurso | 409 IDEMPOTENCY_KEY_REUSED cuando existe evidencia vinculante; nunca ejecutar segundo contenido. |
| VERSION_CONFLICT / CONDITIONS_CHANGED terminal | Resolver intento anterior primero; recuperar versión/condiciones vigentes, presentar diferencias y confirmar nueva intención voluntaria; no sobrescribir automáticamente. |
| 401 o cuenta diferente | Reautenticar la misma cuenta si todavía autorizada; aislar otra cuenta, no replay de datos ajenos. |

Evitar registro PROCESSING persistido fuera de la transacción en reserva síncrona. Si se necesitara en operaciones largas, lease, fencing token comprobado transaccionalmente, recuperación antes de asumir control y no confiar en vencimiento como prueba de aborto. Persistir resultado terminal de negocio según política de errores acordada (no declarar rechazo mientras otro intento puede confirmar), reintentos transitorios acotados. Probar también claves purgadas, formato falso, alteración de fecha/actor/recurso, colisión y revocación. Garantía de no reejecución no equivale a garantía de recuperar resultado tras borrar toda evidencia: DaRa ratificó 7 días de resultado, no retención infinita; falta acordar vía de reconciliación después de la purga sin extender retención de PII indebidamente. Consultas de listados por sí solas no prueban no ejecución. Sin cierre técnico de emisión/recuperación, no aprobar v0.3 ni habilitar operaciones.

### 12.7 P06: reprogramación conforme al nuevo orden ratificado

| Paso candidato (13 operaciones base) | Condición / mutación | Recuperación y visibilidad |
|---|---|---|
| 1 Preparar sustituta | POST `/published-routes/{publishedRouteId}/trips` con referencia `replacesTripInstanceId` y modo preparación (nombres candidatos); ID nuevo, estado candidato PREPARED, bookingEnabled=false, sin Booking activo. Titular autorizado en ambas salidas. | Persistir clave propia; resultado incierto no habilita ni cancela original. Solo propietario consulta preparada. |
| 2 Validar condiciones y planificación | Validar fecha, capacidad, precio, recursos, margen, versiones y vínculo. Propuesta: guardas de recursos y una única sustituta abierta por original; una preparación no admite pasajeros. | Si falla, original permanece; mostrar causa. Protocolo de guardas/expiración pendiente. |
| 3 Cancelar original | POST `/trips/{tripInstanceId}/cancel` con clave distinta; cancelar activas y conservar historial, evento durable. Verificar versión y referencia de sustituta según contrato por definir. | Si cancelación incierta, no activar. Si falla definitivamente, sustituta permanece deshabilitada y recuperable/descartable conforme a política. |
| 4 Verificar cancelación | Replay autorizado / consulta de estado autoritativo y vínculo; no inferir éxito de ausencia. | Solo continuar con resultado definitivo y original CANCELLED. |
| 5 Habilitar sustituta | PATCH `/trips/{tripInstanceId}` con comando de activación y expectedVersion (nuevos DTO candidatos); revalidar original cancelada, vínculo, elegibilidad, hora/horizonte, guardas/intervalos, estado preparado; transición PREPARED→SCHEDULED. | Clave distinta de preparación y cancelación. Si falla o hay incertidumbre, original sigue cancelada, sustituta deshabilitada o estado no concluyente hasta reconciliar. Nunca reactivar original o trasladar reservas automáticamente. |
| 6 Nuevas reservas | Nuevo ID y nuevas condiciones; pasajeros aceptan voluntariamente con nueva intención. | Aviso de salida nueva separado de aviso de cancelación; no mostrar reprogramación completada antes de activación definitiva. |

No usar PATCH genérico de estado libre; comando de activación explícito sujeto a versión y autorización, no aceptar `bookingEnabled=true` del cliente como autoridad. Preparación, cancelación y activación son comandos separados; cada uno debe ser recuperable. La cancelación de una preparación abandonada y liberación de planificación podrían utilizar la operación de cancelación existente mediante semántica específica por estado, pendiente de ratificación; no inventar otra ruta. Original cancelada no significa sustituta habilitada. Si pasa el horario, elegibilidad cambia o conflicto impide activar, informar estado parcial; no recuperar con nueva clave mientras el intento anterior siga incierto. La cancelación original no se revierte. No transferir ni crear Booking sin consentimiento.

**Conflicto de asignación durante preparación:** propuesta de reclamación operativa de sustitución (no hold de asientos) vinculada a la original; no permitir dos salidas habilitadas incompatibles. Validar contra terceros con guardas y posible unión de ventanas de original/sustituta, excluir solo la original vinculada de la comparación de la sustituta preparada, nunca de otras salidas. Activar únicamente tras cancelación definitiva, revalidación y conversión de la reclamación a asignación; cancelar/abandonar preparación libera su reclamación de modo idempotente. Alternativa sin reclamación: revalidar al activar y admitir fallo visible; elección, plazo, liberación y efecto sobre terceros requieren DaRa/Byron. La restricción de unicidad `(publishedRouteId, departureAtUtc)` v0.2 no permite una sustituta a la misma hora de la misma publicación si incluye historial cancelado; no reciclar ID, fabricar horario ni ignorar índice. Definir política explícita si negocio necesita ese supuesto (p. ej. generación/revisión de ocurrencia o unicidad limitada al estado, con trazabilidad); no modificar B03 por inferencia. Mientras no se resuelva, rechazar esa preparación y conservar original. PREPARED y comandos/proyecciones nuevos son propuestas, no estados ni endpoints implementados.

#### Ratificación modular de Coordinación — M-05 opción B (2026-12-12)

La decisión de Coordinación sustituye para este alcance experimental la propuesta de P06 anterior: el reemplazo se crea primero como `PREPARED`, vinculado al mismo conductor y publicación; permanece oculto a otros usuarios y no admite reservas. `RESCHEDULE` cancela en una sola transacción el viaje original y sus reservas activas, manteniendo snapshots de condiciones e historial. Una vez confirmada la cancelación, `ACTIVATE` vuelve a validar disponibilidad, capacidad, elegibilidad del vehículo y conductor, y conflictos temporales. La activación crea una salida reservable; no se transfieren reservas y los pasajeros reservan voluntariamente. Si falla, el reemplazo queda `PREPARED` y la operación se puede recuperar/reintentar de forma idempotente; el original cancelado nunca se reactiva. `DISCARD` solo descarta el reemplazo y no revierte la cancelación original.

La ratificación cubre únicamente estas fases y garantías de autorización, concurrencia, atomicidad, privacidad e idempotencia C08. No ratifica reclamaciones/locks de duración, caducidad PREPARED, posibilidad de reusar misma fecha/hora frente al índice histórico, retención/purga, ni otras decisiones DEC o Gate SDD-1. El código es local experimental, con banderas apagadas por defecto; no se autoriza Testing conectado ni Release.

### 12.8 Alcance de 13 operaciones y trazabilidad C/P

Se conserva la lista de 13 operaciones de 11.2: 11 adaptadas + GET detalle + POST cancelación global. Las modificaciones de semántica en POST/PATCH de salidas para preparación/activación, estados, DTO y recuperación requieren revisión de contrato; no se contabilizan como nuevas rutas. La emisión/recuperación segura de claves puede requerir otro mecanismo; no añadir 14ª operación sin decisión expresa. La instrucción histórica «No generar YAML todavía» queda sustituida únicamente por la actualización candidata de M-05 en `openapi-recurring-v03-candidate.yaml` del 2026-12-12; no equivale a aprobar el YAML v0.3 completo.

| Delta | Política ratificada | Pendiente técnico principal |
|---|---|---|
| C01 | DEC-05 | Fuente y autorización de coordenadas/encuentros, no DEMO |
| C02 | DEC-04/05/06/10 | Defaults, detalle individual, proyección propietario y edición no retroactiva |
| C03 | DEC-01/04/05 | Duración, horarios/horizonte, DTO y autoridad vehículo |
| C04 | DEC-04/05/06/08 | Snapshot, versionado y cálculo autoritativo, privacidad |
| C05 | DEC-02 | Reloj, 204/replay, restitución única |
| C06 | DEC-02/04 | Límite 4 activas, transición global/outbox y excepciones |
| C07 | DEC-06 | PREPARED, activación, guardas y recuperación por etapa |
| C08 | DEC-03 | Emisión, firma/caducidad, retención y reconciliación |
| C09 | DEC-01/04/06 | Guardas de conductor y vehículo, intervalo, ocurrencia y sustitución |
| C10 | DEC-05 | Proyecciones de rol/propiedad/estado, matrícula y DELETE-001 |

### 12.9 DEC-09 — plan de evaluación experimental separada (NO EJECUTADA)

**Objeto:** verificar viabilidad de primitivas de MongoDB y diseño candidato, no implementar controllers, endpoints, app Android, migraciones ni código funcional. Entorno previsto: Windows local con Docker Desktop y réplica MongoDB local aislada mediante Testcontainers o equivalente, dependencias .NET ya disponibles, DB exclusivamente sintética con nombre/credenciales de prueba y ciclo de vida aislado. No conectar Atlas ni usar configuración/secretos/repositorios de producción; no utilizar contenedores de proyecto existentes ni redes externas. Preflight de Docker/contexto local, imagen local y SDK antes de iniciar; si requiere descarga, costo, contexto remoto o instalación no autorizada, detener y reportar. No se ejecutó Docker/.NET en el entorno de preparación (ejecutables no disponibles); los experimentos deben correrse en entorno local autorizado. No se modifica Git ni se crea un recurso de nube. Eliminar solo los recursos efímeros propios creados por el experimento, no volúmenes/contenedores ajenos.

| Caso EXP (identificador de laboratorio, no REC/DELTA/BYRON) | Diseño de prueba y evidencia requerida |
|---|---|
| EXP-01 | Último asiento: dos actores concurrentes, claves distintas, capacidad 1. Exactamente una confirmada, saldo 0, otra rechazo terminal autorizado; ninguna parcial. |
| EXP-02 | Duplicado pasajero+salida: capacidad suficiente, dos claves; máximo una activa, saldo correcto, índice parcial efectivo. Tras cancelar, nueva reserva válida con nueva intención. |
| EXP-03 | Misma clave/huella concurrente; un resultado durable y una mutación; replay mismo ID. Reuso con otro payload/recurso rechazado. |
| EXP-04 | Inyectar fallo antes del commit tras descontar/insertar; verificar aborto de saldo, booking y resultado; recuperación con misma intención. |
| EXP-05 | Simular pérdida de respuesta después de commit verificable; reinicio del cliente y replay mismo resultado; estado actual tras cancelación no resucita. Distinguir simulación de respuesta perdida de error real UnknownTransactionCommitResult; si no se reproduce el segundo, reportarlo NOT_RUN/PARTIAL, no PASS por analogía. |
| EXP-06 | Cancelación individual simultánea, replay y clave distinta; solo una transición y una restitución. Probar frontera antes/en salida según reloj controlado. |
| EXP-07 | Reserva vs cancelación global; cancelación individual vs global; hasta 4 activas; ninguna confirmada residual, saldo correcto, un evento lógico por reserva cancelada globalmente y resultado durable. Probar fallo previo a commit. |
| EXP-08 | Cambios de versión concurrentes, conditionsVersion obsoleta, saldo mutable no invalida por sí solo condiciones; sin sobrescritura ni confirmación con precio/horario anterior. |
| EXP-09 | Crear salidas concurrentes con conductor compartido y vehículos distintos, y vehículo compartido con conductores distintos. Guardas impiden write skew; margen exacto 15 permitido, inferior rechazado; recursos distintos permitidos. |
| EXP-10 | Evaluar primitiva de clave verificable con reloj de servidor simulado: resultado dentro 7d, marcador >=30d, purga simulada, clave vencida/alterada y reuso incompatible; ninguna nueva mutación con clave antigua tras purga. Separar validez de formato de prueba de emisión/recuperación HTTP que aún no existe. |
| EXP-11 | Preparación deshabilitada, cancelación fallida/incierta, activación antes de cancelación rechazada, fallo tras cancelación y recuperación de activación; ninguna transferencia ni doble asignación. |
| EXP-12 | Límites 1..4 asientos, precio 0/10000 minor, espera 10, duración 5/240, cierre T-10, ventana y zona/horizonte según reglas candidatas explícitas; probar valores fuera de límite. |

Método de evidencia propuesto: registrar versión MongoDB, driver, SDK, topología, índices de laboratorio, parámetros/sincronización de carreras, número de repeticiones acordado, aserciones y conteos antes/después, timestamps/resultado de fallos, resultado por caso PASS/FAIL/PARTIAL/NOT_RUN y artefactos de evidencia sin secretos. Para concurrencia usar barrera real y varias repeticiones acotadas, no solo llamadas secuenciales. No afirmar prueba de crash, failover o commit incierto si solo se simuló pérdida de respuesta. No ejecutar ni contabilizar como oficiales los 50 REC, 18 DELTA ni 36 BYRON. Relacionar resultados EXP-01..08 con B04/B05, REC de reserva/cancelación/versionado y DELTA-03/06/07/08/09/13; EXP-09 con DELTA-11/12/18; EXP-10 con DELTA-13/14/15; EXP-11 con DELTA-10; EXP-12 con DELTA-01/05/06/18. Es una relación de cobertura conceptual, no equivalencia de pruebas. Validación local no acredita topología, permisos, comportamiento o costo de Atlas real; cualquier evaluación de ese entorno requiere autorización y evidencia aparte. Todos los EXP están NO EJECUTADOS al corte.

### 12.10 Dictamen de situación y puertas restantes

| Responsable | Entregable / decisión específica restante |
|---|---|
| Mark | Conformidad técnica condicionada con políticas DEC-01..10; consolidar candidato, preparar y ejecutar laboratorio aislado conforme a DEC-09, especificar mecanismo de caducidad y emisión/reconciliación, estados PREPARED/activación y errores; presentar evidencias y limitaciones. No afirmar PASS antes de correr. |
| Byron | Revisar diseño y evidencias experimentales de carreras, atomicidad, guardas, idempotencia postpurga, cancelación/reprogramación; distinguir pruebas históricas y nuevos requisitos. Dictamen definitivo aún no emitido. |
| Ame | Revisar cambios concretos de límites, precio cero, cierre T-10, domingo, visibilidad de matrícula, detalle de propietario, PREPARED y activación, recuperación de claves y UX parcial. No volver a solicitar inventario ni conformidades ya recibidas. |
| DaRa | Ratificar aspectos no fijados: fuente de duración y ubicación/vehículo, reglas de borde/horizonte y espera mínima, emisión/caducidad exacta y reconciliación, política de preparación/reclamación y expiración, sustitución misma hora, privacidad/retención y avisos/incident management; confirmar si las 13 operaciones bastan tras diseño. No repetir ratificación de las diez decisiones ya tomadas. |
| Seguridad/Ulises | Revisión de autorización, firma/rotación, aislamiento, exposición de matrícula y retención compatible con DELETE-001; viabilidad real de Atlas no demostrada por prueba local. No conexión a entorno productivo. |

**Dictamen actual de Backend propuesto para revisión:** favorable a las políticas ratificadas y al diseño de evaluación experimental; condicionado a resolución de C08, reprogramación, proyecciones, validación local y revisión conjunta. No es dictamen firmado de Ame/Byron ni aprobación Gate. Tras evidencia experimental y cierre de decisiones concretas, preparar YAML v0.3 separado, validar estructura/ejemplos sintéticos y registrar diferencias con v0.2, elevar dictamen conjunto a DaRa. No presentar 13 como número definitivo si recuperación exige ampliación autorizada. No ejecutar pruebas oficiales hasta autorización específica y criterios correspondientes.

**Estado final de este corte:** REC-01…50 NOT_RUN; DELTA-01…18 NOT_RUN; 36 casos BYRON-001 NOT_RUN (históricamente PLANEADOS); EXP no ejecutados. No sumar como casos únicos. R-01…R-30 y D-1…D-9 preservados, R-30 actualizado documentalmente sin cierre global. #11/#12 intactas. PR Android #13 integrado documentalmente. OpenAPI v0.2 intacto. Gate SDD-1 NO APROBADO. Sin implementación de endpoints, Room 6→7, cambios AAB, Google Play, nuevos merges, push ni despliegues; presupuesto adicional $0 MXN. Esta matriz se entrega para revisión, sin commit ni publicación; única autorización nueva de ejecución: experimentación local sintética bajo DEC-09.

---

## 13. Consolidación contractual solicitada por DaRa — entrega objetivo 01/12/2026

**Estado vigente:** este apartado actualiza los estados históricos de las secciones 1–12, sin sustituir OpenAPI v0.2 ni renumerar B, C, P, R, D, REC, DELTA o BYRON. DEC-01…10 permanecen ratificadas; DaRa acepta unidades menores 0…10000 MXN por asiento y la separación conceptual `version`/`conditionsVersion`. Las reglas de implementación que siguen son **PROPUESTAS PARA REVISIÓN**, salvo las políticas explícitamente ratificadas. Conformidad técnica conjunta pendiente. Gate SDD-1 NO APROBADO. Publicación documental en `feature/backend-recurring-bookings-contract` autorizada por el mensaje de coordinación, sujeta a preflight de automatizaciones externas y presupuesto; sin nuevos merges, implementación funcional, migraciones, modificación de Google Play/AAB ni despliegues. No se presupone permiso para publicar o integrar las ramas Mock. Presupuesto adicional: $0 MXN.

### 13.1 Evidencia DEC-09 y situación de integración

Ejecución local reportada el 30/11/2026, 22:52 hora de México (01/12/2026 04:52 UTC), esquema `DEC09-REC-LAB-001`, generación 2026-12-01T04:52:13.1699727Z. Compilación Release con SDK 10.0.404, runtime 10.0.15, 0 advertencias y 0 errores; MongoDB 7.0.45 local, réplica rs0, driver 3.13.0.0. 12 grupos, 36/36 repeticiones completadas, 5 PASS_PRIMITIVE, 7 PARTIAL, 0 fallos reportados. Alcance sintético, no API de producto.

| ID | Estado (3/3 cada uno) | Alcance y limitación |
|---|---|---|
| EXP-01 | PASS_PRIMITIVE | Competencia por último asiento entre dos actores. |
| EXP-02 | PASS_PRIMITIVE | Duplicado activo, cancelación y nueva intención. |
| EXP-03 | PASS_PRIMITIVE | Misma clave concurrente, replay y huella incompatible. |
| EXP-04 | PASS_PRIMITIVE | Aborto tras escrituras y reintento con misma intención. |
| EXP-05 | PARTIAL | Pérdida de respuesta simulada; no caída ni commit ambiguo reales. |
| EXP-06 | PASS_PRIMITIVE | Cancelación individual concurrente, replay y frontera de reloj. |
| EXP-07 | PARTIAL | Cancelación global frente a reserva/cancelación, outbox y aborto; sin carga ni entrega. |
| EXP-08 | PARTIAL | Versiones y condiciones obsoletas; sin carrera de elegibilidad ni cliente. |
| EXP-09 | PARTIAL | Guardas y margen UTC sintético; sin planificación completa. |
| EXP-10 | PARTIAL | HMAC, expiración y purga simulada; sin emisión HTTP, rotación ni integración. |
| EXP-11 | PARTIAL | Preparación/activación, rollback y no traslado; sin protocolo completo de expiración. |
| EXP-12 | PARTIAL | Límites numéricos y UTC; sin calendario IANA ni DTO de producto. |

Paquete local reportado `Rutitas_DEC09_Entrega_20261130-225914.zip` (21034 bytes). No se obtuvo su hash en la salida compartida; no se han inspeccionado directamente los archivos resultantes de esa ejecución. El conteo no cambia REC-01…50, DELTA-01…18 ni 36 casos BYRON-001: todos NOT_RUN. No sumar conjuntos de pruebas potencialmente solapados. No repetir laboratorio sin cambio justificado. Ulises reporta preparados Azure AI Content Safety F0, Azure Maps Gen2 y Atlas M0 con tres nodos MongoDB 8.0.39; no se acredita por ello atomicidad SR-10 en Atlas ni consumo real de proveedores desde Backend. API inicial y DELETE-001 integrados (11 operaciones reportadas); MAPS/Content Safety aportan seis operaciones Mock experimentales locales, no integradas según evidencias previas. ANDROID-006 PR #13 MERGED documental, SHA 1b75eefb84f4e3fc30364ee848c10d5bc8abfd06; no acredita funcionalidad. CI de este incremento documental todavía no ejecutado/verificado.

### 13.2 C04 — reglas concretas de versionado y control de carreras

Propuesta: `version` y `conditionsVersion` enteros positivos monotónicos del recurso; no usar reloj del cliente como versión. `conditionsVersion` identifica el contenido material de una salida, no la capacidad disponible. La reserva valida la versión de condiciones y el saldo/estado/reloj de forma autoritativa en la misma transacción que escribe la salida y el Booking. Reintentos transitorios revalidan, sin cambiar silenciosamente la intención. `expectedVersion` en edición/activación/cancelación global evita sobrescritura. No imponer `version` de una lectura como condición de reserva si solo cambió saldo y aún existe capacidad.

| Mutación | version | conditionsVersion | Regla propuesta |
|---|---|---|---|
| Reserva o cancelación individual efectiva | +1 | Sin cambio | Una sola modificación de saldo por transición. |
| Replay, rechazo, lectura o edición sin efecto | Sin cambio | Sin cambio | No mutar dos veces. |
| Precio, fecha/hora, origen/destino, encuentro, vehículo, espera o duración materiales | +1 | +1 | Sin activas y con validación de edición; con activas, reprogramación/nueva aceptación cuando corresponda. |
| Capacidad total | +1 | +1 (propuesto como condición material) | Nunca menor a ocupación ni superior a asientos autorizados; con activas no modificar en silencio. Requiere ratificación de su carácter material. |
| Disponibilidad calculada a partir de saldo | Sin mutación propia | Sin cambio | Derivada, no valor aceptado del cliente. |
| Activación, cancelación completa o descarte efectivo | +1 | Sin cambio si no cambia el contenido | El estado y elegibilidad se comprueban por separado; no habilitar por saldo positivo. |
| Modificación de defaults de publicación | +1 de publicación | Sin efecto retroactivo en salidas | Materializar condiciones de cada salida, no sobrescribir snapshots. |

Snapshot mínimo inmutable de la versión aceptada, precio unitario y total en centavos, moneda MXN, cantidad, horario/recorrido/punto, vehículo y conductor públicos mínimos e instante servidor. No matrícula ni contacto personal. Total = cantidad × precio unitario, máximo 40000 centavos para cuatro plazas. Sin cobros. Conflicto terminal VERSION_CONFLICT/CONDITIONS_CHANGED: resolver primero la intención previa si incierta, refrescar recurso, mostrar diferencias, obtener nueva aceptación y solo después iniciar una nueva intención. Guardas sobre elegibilidad y recursos deben impedir revocación concurrente ignorada; no acreditadas por EXP-08. Byron y Ame deben revisar tabla; DaRa ratificar capacidad como condición material.

### 13.3 C10 — matriz de privacidad para aprobación de Seguridad y DaRa

P = permitido con autorización vigente y fuente verificada; M = mínimo necesario; X = excluido; C = condicionado a política explícita. V = usuario autenticado con visibilidad de salida; O = conductor propietario en su publicación/salida; B = pasajero titular de reserva CONFIRMED; D = conductor titular respecto a reservas de su propia salida; H = titular de historial CANCELLED. Roles no son acumulables por mera declaración del cliente; comprobar JWT, titularidad y estado en cada respuesta. O/D no adquieren acceso a datos privados de terceros por poseer un vehículo/salida.

| Campo/grupo de datos | V | O | B | D | H | Persistencia/condición |
|---|---|---|---|---|---|---|
| ID remoto opaco de publicación/salida, versión, estado | P | P | P | P | M | Room por entorno/cuenta/tipo; refrescar vigencia; historial solo propio. |
| Ruta, horario, duración, espera, precio y disponibilidad | P | P | P | P | M | Historial conserva condiciones aceptadas, no saldo vigente inventado. |
| Perfil conductor: ID público opaco, nombre mostrado, valoración si verificable | M | P (propio) | M | P (propio) | M | Sin correo, teléfono, domicilio; no valoraciones DEMO. |
| Vehículo: marca/modelo/color y plazas autorizadas | M | P (propio autorizado) | M | M | M | Sin documentos, póliza ni identificadores internos en vistas públicas. |
| Matrícula completa de vehículo | X | C (propio autorizado) | C | X salvo acceso propio autorizado | X | Propuesta: solo si necesaria durante reserva confirmada y ventana aprobada; no Room ni caché HTTP de esa proyección. Hasta ratificación, excluir de respuesta conectada. |
| Encuentros públicos autorizados e IDs estables | P | P | P | P | M | Sin coordenadas ficticias ni ubicación privada; H solo punto histórico mínimo autorizado. |
| Punto elegido, plazas, ID y estado de reserva | X | X salvo D | P (propia) | M | M | Nunca listado público de pasajeros; D solo su salida, historial mínimo según política. |
| Pasajero: identificador opaco y nombre mostrado mínimo | X | X salvo D | P (propio) | M para activa; historial condicionado | M (propio) | No teléfono, correo ni ubicación en tiempo real. |
| Correo/teléfono personales, domicilio, documentos, ubicación en tiempo real, credenciales | X | X en este contrato | X | X | X | No incluir en estos DTO ni logs; funciones legítimas separadas no evaluadas aquí. |
| Sustituta PREPARED, vínculo y restricciones de edición | X | P | X | X salvo O | X | Solo titular autorizado; sin datos de pasajeros ajenos. |
| Snapshot de condiciones aceptadas | X | X salvo D mínimo | P (propia) | M | M | Retención por definir con Seguridad y DELETE-001; no conservar PII indefinidamente. |

HTTP `Cache-Control: no-store` para proyecciones privadas, resultados de mutación y replay. Separar DTO públicos, de propietario, pasajero confirmado y conductor titular. No guardar datos adicionales temporales en Room, caché HTTP, logs, analítica o backups de cliente. Limpiar memoria/ViewModels, persistencia permitida y sesión al cambiar cuenta, perder autorización o cancelar; no exhibir datos privados antiguos estando offline si no se puede confirmar vigencia. Invalidar acceso temporal al pasar a CANCELLED. Replay devuelve resultado histórico mínimo autorizado, jamás prevalece sobre autorización actual ni acredita estado vigente. No afirmar borrado de copias externas por limpiar UI. Ulises/DaRa deben concretar ventana y forma de matrícula, campos mínimos de pasajeros, retención, purga y DELETE-001 antes de aprobar esta matriz como definitiva; no habilitar información privada mientras falte política.

### 13.4 P06/C07/C09 — máquina candidata de reprogramación

Propuesta de estados de salida: SCHEDULED y CANCELLED según alcance anterior; PREPARED aún candidato, solo propietario y `bookingEnabled=false`. Los estados locales de intención (`PREPARING`, `CANCELLING_ORIGINAL`, `ACTIVATING`, `RESULT_UNKNOWN`, `FAILED_RETRYABLE`, `COMPLETED`) no son estados Booking ni se envían como autoridad al servidor. Descarte de una preparada requiere comando explícito autorizado y resultado durable; no introducir eliminación física de historial.

| Etapa/comando | Precondición y efecto | Fallo/recuperación |
|---|---|---|
| Preparar, POST de salida | Titular y original elegible, versiones, recursos/condiciones válidos, ID nuevo, una sustituta abierta por original, sin Booking ni retención de asientos. | Original sigue intacta. Ante incertidumbre repetir misma clave/intención; no cancelar. |
| Validar | Revalidar intervalos, duración, horizonte, elegibilidad, capacidad y vínculo; no prometer disponibilidad futura. | Bloquear siguiente etapa si no concluyente. |
| Cancelar original, POST cancel | Titular, antes de salida, versión y vínculo; una unidad consistente cancela activas, restituye una vez y registra eventos durables. | Sin resultado definitivo, sustituta no habilitada; no inferir resultado por ausencia. |
| Verificar cancelación | Evidencia durable autorizada y original CANCELLED; consultar estado vigente. | Mantener RESULT_UNKNOWN si no existe certeza. |
| Activar, PATCH comando explícito | Solo PREPARED del titular, original vinculada CANCELLED, sin reservas en sustituta, versiones vigentes, elegibilidad/recursos/tiempo revalidados bajo guardas. | Si falla, original sigue cancelada; informar sustituta no habilitada. Resolver intento antes de reintentar. |
| Reservar nueva salida | Solo SCHEDULED habilitada y nueva aceptación voluntaria. | Sin traslado, sin reactivación automática. |
| Descartar/expirar preparada | Propuesta: máximo 24 h o T-10 de sustituta, lo primero; sin operación incierta pendiente; transición terminal auditada, liberación única de eventual asignación. | Si original ya cancelada, informar estado parcial definitivo; conservar historial; no restaurar original. |

Propuesta preferida sin reclamación temporal de conductor/vehículo al preparar; se informa posibilidad de fallo posterior y se revalida al activar. DaRa debe elegirla frente a reclamación operativa temporal con guardas, plazo y liberación; ninguna equivale a retener plazas. Rechazar sustitución misma publicación/mismo UTC mientras no se apruebe política compatible con unicidad histórica. No reciclar IDs ni inventar horarios. Guardas por tipo/ID de conductor y vehículo en orden determinista, escritura/consulta/mutación en misma transacción, excluir original solo cuando corresponda al protocolo autorizado. Intervalos UTC semiabiertos y margen único de 15 min; igualdad exacta compatible. Fuente de duración/espera pendiente; no duplicar tiempo. Una única preparada abierta por original, transición y vínculo protegidos por condición/índice a validar. Cada etapa tiene clave y payload original propios; intención local durable por entorno/cuenta con IDs, versiones, etapa, claves, estado de envío y evidencia; no depender de ViewModel. EXP-09 y EXP-11 son parciales. No afirmar atomicidad de todo el procedimiento.

### 13.5 P03/C08 — emisión y expiración, decisión de alcance pendiente

Se mantienen las 13 operaciones candidatas de 11.2/12.8 (6 lecturas y 7 escrituras). Evaluar emisión dedicada `POST /api/v1/idempotency/keys` como **propuesta fuera del alcance autorizado**, no agregarla al YAML ni presentarla como 14ª aprobada. Las lecturas actuales no acreditan emisión uniforme para altas sin ID; introducirla en GET requeriría revisar semántica, caché, autorización y reintentos. No ocultar una operación adicional ni sacrificar seguridad para mantener el número.

Candidato: JWT vigente, intención UUID persistida localmente, operation/resourceId condicional y fingerprint canónico; emisión deduplicada por entorno/cuenta/intención con parámetros inmutables, no reserva recursos. Credencial autenticada por servidor con versión, kid, nonce, cuenta/entorno, operación/recurso, huella e iat/exp; HMAC-SHA-256 candidato, algoritmo fijo, custodia/rotación/revocación por Seguridad; sin token completo o JWT en registros. Al mutar, verificar autorización vigente, firma, reloj y huella tipada (método/versión/ruta/DTO/versiones, omisión versus null); vectores compartidos Kotlin/C# pendientes. Las siete escrituras cubiertas son alta/edición de publicación, alta/edición de salida, alta de reserva, cancelación individual y global. No confundir emisión con autorización de negocio.

Admisión propuesta 24 h desde emisión (estricta `now < exp`), recuperación ratificada 7 días (origen propuesto resultado terminal), marcador mínimo ratificado >=30 días (origen propuesto máximo entre admisión y resultado terminal). No purgar incertidumbre. Resultado mínimo, saldo, Booking y snapshot en transacción; resolver commit incierto conforme a driver, no convertir timeout en rechazo ni nueva clave. Replay autorizado recupera resultado original mínimo y consulta vigente separada. Marcador purgado + credencial vencida no admite nueva mutación. La protección de la credencial antigua no equivale a reconocer indefinidamente un UUID arbitrario de cliente después de purgar todos los metadatos de emisión: no reemitir automáticamente una intención que pudo ejecutarse; reconciliar evidencia durable autorizada o mantener RESULT_UNKNOWN. DaRa y Ulises deben definir si se requiere garantía adicional de deduplicación de emisión postpurga; C08 sigue bloqueante. EXP-10 no probó emisión HTTP, rotación ni integración; EXP-05 no probó commit ambiguo real. No asumir que se aprobó el endpoint ni el plazo de 24 h.

### 13.6 DTO y errores — cambios candidatos para conciliación

Conservar 17 esquemas históricos de v0.2 sin alteración. Tabla de diferencias preliminares (no sustituye validación del YAML): tipos y campos restantes se concilian con inventario real antes del candidato definitivo. R requerido propuesto, O opcional, S servidor, A entrada validada. IDs remotos String opacos independientes de Long locales.

| Esquema/área | Delta candidato clave |
|---|---|
| Location/PickupPoint | name:String R, lat/lng numéricos R verificados; pickupPointId:String S, orden entero S, punto perteneciente a salida. No (0,0) como sustituto ni coordenada DEMO. |
| Money | amountMinor entero no negativo, currency=MXN; precio unitario <=10000, total S <=40000. |
| VehiclePublic/DriverPublic | Campos mínimos conforme 13.3; fuente autoritativa y elegibilidad; sin placa pública ni calificación inventada. |
| PublishedRoute | ID, catálogo, defaults, origen/destino, recurrencia MON…SUN, hora local/zona IANA, capacidad por vehículo, version y status; propietario recibe restricciones de edición S. |
| TripInstance | ID, publicación, fecha civil/hora/zona/UTC, duración 5…240, llegada estimada O separada, espera máximo 10, capacidad/saldo, precio/puntos, conductor/vehículo, versiones, status/bookingEnabled S; replacesTripInstanceId O condicionado. |
| AcceptedConditions/Booking/DriverBooking | Snapshot mínimo inmutable, total S; estado remoto CONFIRMED/CANCELLED; proyecciones autorizadas de reserva propia y conductor titular; no estados de sincronización locales. |
| Create/UpdatePublishedRouteRequest | Defaults autorizados A, edición expectedVersion R y campos explícitos O; sin modificar salidas ya materializadas. |
| Create/UpdateTripInstanceRequest | Fecha/hora/zona, duración, espera, capacidad, precio, recursos y puntos A, versión, comando preparación/activación/edición candidato; no aceptar saldo o estado libre del cliente. |
| CreateBookingRequest | seats:int R, pickupPointId:String R, acceptedConditionsVersion:int R; actor JWT, total S; compare y descuento atómicos. |
| CancelTripRequest/Result | expectedVersion, motivo codificado y vínculo O; resultado final con ID, estado, versión, motivo/instante, número afectado y eventos registrados, no prueba de entrega. |
| Problem | code estable, status HTTP, traceId y detalle seguro opcional; sin PII ni existencia de recursos ajenos. |

Errores candidatos a conciliar con v0.2: 400 VALIDATION_ERROR/TIME_INVALID/INVALID_IDEMPOTENCY_KEY (corregir entrada si no hay incertidumbre); 401/403/404 autorización y visibilidad; 409 NO_SEATS/BOOKING_EXISTS/BOOKING_CLOSED, DRIVER_SCHEDULE_CONFLICT/VEHICLE_SCHEDULE_CONFLICT/VEHICLE_NOT_ELIGIBLE, VERSION_CONFLICT/CONDITIONS_CHANGED, IDEMPOTENCY_KEY_REUSED/IDEMPOTENCY_KEY_EXPIRED; 409 OPERATION_IN_PROGRESS o 503 temporal (RESULT_UNKNOWN, conservar intención y clave); 429 Retry-After, 500/503 ambiguos no prueban rechazo. Diferenciar expiración de admisión de resultado purgado sin revelar información ajena. `bookingEnabled=false` no equivale solo a falta de plazas; motivo autorizado derivado del servidor debe distinguir estado, cierre, elegibilidad y disponibilidad, sin exponer preparada a terceros. Cierre de nuevas reservas en T-10, cancelación individual y global antes de salida; UTC autoridad servidor. Propuestas aún pendientes: espera mínima 0, horizonte reserva 30 días UTC inclusivo, recurrencia 30 fechas civiles contando inicial, no recurrente sin días, fuente de duración/ubicación, motivos y notificaciones, nulabilidad/compatibilidad exacta DTO. No generación automática. No nuevo YAML hasta conciliación.

### 13.7 Dictamen y acciones de publicación

Mark: conformidad técnica favorable condicionada a revisión de estas propuestas y límites de evidencia. Ame: confirmar diferencias específicas DTO/UX, privacidad y persistencia de intención (no repetir inventario). Byron: dictamen P01/P02/P03/P06 con observación concreta de atomicidad, expiración, carreras y estados. Ulises: privacidad y retención, firma/rotación/revocación, evidencia de capacidad transaccional del entorno Atlas autorizado; no compartir secretos. DaRa: ratificar decisiones aún abiertas y decidir ampliación C08; autorización de implementación/merge/despliegue es distinta de ratificación conceptual y publicación documental. No pedir ratificación de DEC-01…10 nuevamente.

Publicar únicamente cambios documentales conciliados en rama existente `feature/backend-recurring-bookings-contract`, identificar el archivo canónico de matriz y preservar cambios locales no incorporados; no crear rama nueva. Conservar SHA-256 histórico de OpenAPI v0.2 `CC0E81B2CD231CD8311D0B73752F289FDF300EE662AA7CA232FE4746D3C6D61C`; comprobar antes/después en repositorio real. Antes de push/PR, confirmar automatizaciones externas Vercel/Azure y presupuesto sin modificar infraestructura. Revisar diff, un commit documental acotado, PR Draft existente o apertura del PR documental si no existe y está autorizado; registrar URL, SHA y CI reales, nunca inventarlos. No cerrar Gate SDD-1 por éxito de CI documental. Los estados históricos no se borran. Reservas #11/#12 intactas por regla, sin modificación ni auditoría de contenido en esta ronda. E23/E26/E27 excluidas del MVP conectado; no importar ACCEPTED/BookingEntity legado ni duplicar descuentos. REC/DELTA/BYRON NOT_RUN. No se ha modificado Git ni ejecutado CI desde la elaboración de este apartado.

**Fuentes de esta actualización:** mensajes de Ame, Ulises y DaRa compartidos por Backend; secciones 11–12 de esta matriz; salida de PowerShell DEC09-REC-LAB-001 y generación del ZIP; `PROPUESTAS_CIERRE.md`, `Rutitas_DEC09_Resultado_y_Decisiones.md`, `Rutitas_C08_Propuesta_Contrato_01Dic.md` (insumos previos, no nuevos documentos requeridos en el repositorio). Las nuevas reglas técnicas son propuestas de Backend para revisión, no dictamen de los demás responsables.


### Actualizacion de autorizaciones modulares - 30/11/2026

La nueva autorizacion expresa de DaRa prevalece sobre las
restricciones de alcance anteriores cuando corresponda.

- MAPS Mock: consolidacion, pruebas, commit, push y PR independiente autorizados.
- Content Safety Mock: implementacion, validacion, commit, push y PR independiente autorizados.
- Ambos mocks deben identificarse como simulados y no sustituir silenciosamente servicios reales en produccion.
- OpenAPI v0.3: alcance candidato ampliado de 13 a 14 operaciones.
- Nueva operacion candidata autorizada: POST /api/v1/idempotency/keys.
- Admision de claves: 24 horas desde su emision.
- Recuperacion de resultados: 7 dias desde resultado terminal.
- Marcadores: minimo 30 dias desde el mas tardio entre vencimiento de admision y resultado terminal.
- No purgar automaticamente operaciones irresueltas.
- No reemitir claves automaticamente ante resultados inciertos.
- Una credencial vencida nunca permite ejecutar nuevamente una operacion.
- La ausencia de un registro no demuestra que una operacion no ocurrio.
- Modulo A: desarrollo aislado de publicaciones autorizado; escrituras conectadas condicionadas a idempotencia validada.
- Modulo B: desarrollo funcional de salidas condicionado al cierre de DTO, estados y transiciones.
- Modulo C: modelos, interfaces y pruebas aisladas autorizados; activacion de escrituras condicionada al dictamen tecnico.
- Ulises revisara seguridad, firma, rotacion, revocacion, retencion e infraestructura.
- Ame y Mark validaran canonicalizacion compartida Kotlin/C#.
- Cada modulo tendra rama, commits, PR, CI y evidencias independientes.
- Los merges a main requieren revision individual.

Esta actualizacion registra la autorizacion recibida.
No acredita implementacion de las 14 operaciones ni sustituye
el contrato OpenAPI v0.2.

El YAML v0.3 de 14 operaciones sigue pendiente de consolidacion.

Gate SDD-1 global: NO APROBADO.
Escenarios oficiales REC, DELTA y BYRON: NOT_RUN.
Reservas historicas #11 y #12: conservar intactas.
E23, E26 y E27: excluidas del MVP conectado.

Sin datos reales, consumo real de Azure, migraciones productivas,
despliegues, modificaciones de Google Play ni AAB firmado.

Presupuesto adicional autorizado: 0 MXN.


## 14. OpenAPI v0.3 candidato — consolidación 01/12/2026

Se incorpora `openapi-recurring-v03-candidate.yaml`, derivado de v0.2 sin modificar sus bytes ni los escenarios históricos. 14 operaciones (6 lecturas, 7 mutaciones de negocio con credencial emitida y 1 emisión). 30 esquemas. Candidato NO IMPLEMENTADO; Gate SDD-1 NO APROBADO. La autorización de DaRa amplía el alcance, no ratifica los DTO ni activa escrituras. Las reglas pendientes de 13.2–13.6 se conservan como propuestas.

- C08: admisión 24 h desde emisión, recuperación 7 días desde resultado terminal, marcadores mínimo 30 días desde el más tardío entre expiración y terminal. Retener emisión durante horizonte aplicable, sujeto a privacidad; no purgar irresueltas, no reemitir automáticamente ante incertidumbre. La credencial vencida jamás vuelve a ejecutar. La ausencia de registro no prueba no ejecución; reconocimiento indefinido de intentId no garantizado después de purga. Firma, custodia, rotación, revocación y canonicalización Kotlin/C# pendientes.
- DEC-01/04: capacidad 1–4, precio 0–10000 centavos, total 0–40000, duración 5–240, espera máxima 10, margen 15, horizonte 30, cierre T-10. Fuente de duración, mínimo de espera 0, frontera de horizonte y zona piloto son candidatos.
- DEC-05/06: proyecciones visibles y propietarias separadas; matrícula completa excluida de este candidato hasta ratificación de privacidad. Historial mínimo de pasajero; sin contactos. PREPARED, DISCARD y ACTIVATE candidatos; preparar, validar, cancelar original, verificar, activar y reservar voluntariamente. Sin traslado ni reactivación automática.
- Versionado: `version` para mutaciones, `conditionsVersion` para condiciones materiales; cambios ordinarios de saldo no invalidan condiciones. Capacidad total como cambio material pendiente de ratificación.
- CI de PR #13 MAPS 330/330 y PR #14 Content Safety 381/381 verificados independientemente; sin merge. Content Safety auditoría nativa PARTIAL/MERGE NO-GO.
- Validación local de este YAML: referencias, 14 operationId únicos, siete mutaciones con clave, metamodelos JSON Schema y 31/31 ejemplos sintéticos PASS. Validador OpenAPI completo: PASS. No prueba de HTTP, atomicidad, Kotlin, MongoDB ni aceptación del producto. REC/DELTA/BYRON NOT_RUN.

Módulo A autorizado en aislamiento, escrituras conectadas bloqueadas hasta idempotencia. B condicionado a DTO/transiciones, C modelos/interfaces/pruebas aisladas. E23/E26/E27 excluidos; #11/#12 intactas por regla. Sin consumo Azure, datos reales, migraciones, merge ni despliegue. Presupuesto adicional 0 MXN.
