# BACKEND-RECURRENT-05 — Candidato contractual v0.2

**Fecha:** 28/11/2026. **Estado:** exclusivamente documental, conformidad tripartita de principios con observaciones; Gate SDD-1 y ratificación final pendientes. NO IMPLEMENTADO. Base oficial inspeccionada: `ffe93e73381a556ba0ffff48172599fbfd4f51ce`. No reemplaza los siete endpoints originales ni altera DELETE-001, MAPS-001 o Content Safety. No migra Room ni modifica datos. Presupuesto adicional 0 MXN.

## Fuentes

- Paquete BACKEND-RECURRENT-03, SHA-256 `639842A8334D77B88F3A2BFCFCE9D1D5CDFC41DF8A3F3B14579037EFC83CCC40` (OpenAPI v0.1, 7 operaciones, 13 esquemas; validado en Windows).
- Paquete ANDROID006, SHA-256 `1C29589E89AB9341D311FE1F77D3A752E5EC61AB0DB610F15EA3006903A325B7` (especificación, matriz, decisiones).
- BACKEND-RECURRENT-04 y respuesta de Ame del 28/11/2026: conformidad con separación catálogo/publicación/salida y mapping de IDs; cuatro operaciones admitidas como candidatas para revisión; garantías de capacidad, horarios, titularidad, concurrencia y reintentos.
- DaRa: autorización de documentación conciliada, rama `feature/backend-recurring-bookings-contract`, commit, push, PR Draft y CI sujetos a comprobación previa de automatizaciones y gastos. No implementación, migraciones, merge ni despliegues.
- ANDROID-005 PR #12 integrado el 28/11/2026 y ratificado por DaRa; merge `c0374d72616925a18f1c2c136905e8cf9b9061ce`, verificado en GitHub; SHA `15417365c923462127b121b34a3f45e77e605e9f` confirmado en GitHub; run #69 con tres jobs verdes. 109 pruebas locales y seis controles combinados son reportados por Ame; no forman parte de las pruebas de esta propuesta.

## Requisitos e invariantes

R01. Separar catálogo, publicación, salida y reserva. R02. Identidad de pasajero derivada del JWT; elegibilidad del conductor y titularidad evaluadas en servidor (el rol driver no existe en el contrato original). R03. Una reserva activa por pasajero y salida; salidas distintas permitidas. R04. Cada salida tiene saldo propio. R05. Reserva, cancelación, saldo, restricción única y resultado idempotente atómicos. R06. Backend autoridad conectada; intención local no confirma asiento. R07. Preservar #11 y #12 sin asignar fechas, IDs, estado o saldo. R08. Edición de salida no reduce capacidad debajo de ocupación ni cambia horario con reservas activas. R09. Control de versión y autorización de toda escritura. R10. Fechas civiles y UTC coherentes, zona IANA. R11. Reintento de resultado incierto con misma clave. R12. Sin cambios en los contratos históricos.

## Delta v0.1 → v0.2 (candidato)

Se mantienen las siete operaciones de v0.1 y se agregan cuatro, todas NO IMPLEMENTADAS. Cambio de campo `timeZone` a `timeZoneId` (ruptura únicamente de candidato no publicado); se agrega `departureLocalTime` a salida como snapshot y `version` a publicación y salida. `expectedVersion` requerido al editar. Se agrega `scope=mine` a GET de publicaciones para que el conductor autorizado pueda recuperar sus publicaciones propias, incluidas inactivas. No se expone identidad privada. No se ofrece cancelación de salida ni reprogramación masiva en este candidato. PATCH de publicación solo patrón y capacidad por defecto: no modifica geometría, catálogo, zona, titularidad ni estado. PATCH de salida solo fecha, hora y capacidad. El equipo debe ratificar este alcance conservador o definir operaciones adicionales. Ninguna edición de publicación modifica salidas materializadas.

### Operaciones

| Método | Ruta relativa a /api/v1 | Respuesta |
|---|---|---|
| GET | /published-routes | 200 PublishedRoutePage |
| POST | /published-routes | 201 PublishedRoute |
| PATCH | /published-routes/{publishedRouteId} | 200 PublishedRoute |
| GET | /published-routes/{publishedRouteId}/trips | 200 TripPage |
| POST | /published-routes/{publishedRouteId}/trips | 201 TripInstance |
| GET | /trips/{tripInstanceId} | 200 TripInstance |
| PATCH | /trips/{tripInstanceId} | 200 TripInstance |
| POST | /trips/{tripInstanceId}/bookings | 201 Booking |
| GET | /trips/{tripInstanceId}/bookings | 200 DriverBookingPage |
| GET | /bookings/me | 200 BookingPage |
| POST | /bookings/{bookingId}/cancel | 204 |

Todas requieren JWT; escrituras requieren Idempotency-Key. 401 identidad inválida; 403 actor sin permiso funcional; 404 recurso no visible/ajeno; 400 datos inválidos; 409 conflicto; 429 límite; 500/503 error seguro y posible resultado incierto. Los seis nuevos códigos de conflicto son VERSION_CONFLICT, CAPACITY_BELOW_OCCUPIED, TRIP_HAS_ACTIVE_BOOKINGS, DUPLICATE_TRIP_OCCURRENCE, HISTORICAL_CAPACITY_UNRESOLVED, PUBLICATION_NOT_EDITABLE. Respuestas con Problem y code estable; no exponer datos sensibles. El JSON Schema verifica forma, no integridad referencial ni reglas dependientes de persistencia. El error no acredita rollback salvo resultado terminal inequívoco.

## Integridad y atomicidad (principios favorables de Byron; mecanismos pendientes)

Propuesta de índice único parcial para CONFIRMED sobre (passengerId, tripInstanceId), excluyendo legacy; validar soporte de MongoDB/topología y SQLite/Room antes de implementar. Si PENDING remoto retiene plazas, deberá entrar en unicidad y saldo, con expiración explícita. Candidato remoto inicial CONFIRMED/CANCELLED; PENDING_SYNC y RESULT_UNKNOWN pertenecen a intención local, no al DTO conectado. No se declara acuerdo final sobre estados.

La transacción lee autorización vigente, salida y saldo; compara versión cuando proceda, aplica condición de capacidad/estado/fecha, inserta reserva o transición de cancelación, modifica saldo y versión de salida y persiste resultado idempotente. El saldo no se acepta del cliente. Una cancelación restituye como máximo una vez; edición y reserva concurrentes se serializan mediante escrituras condicionales en la misma salida. La versión se incrementa en las mutaciones de saldo, capacidad, horario y estado relevantes. Los cambios de permiso y eliminación de cuenta requieren política de concurrencia futura con DELETE-001, sin alterar dicho módulo. No hay fallback sin transacción.

Propuesta de idempotencia: ámbito actor autenticado + clave, fingerprint normalizado de método, ruta, contenido y versión esperada; no reutilizar para otro recurso. Verificar permiso antes de revelar replay; resolver resultado durable antes de comprobar una versión que pudiera haber cambiado por la propia escritura. Replay reproduce resultado original, no promete estado actual; reconciliar por GET. Ante commit incierto, reintentar commit/reconciliar según garantías del driver, no repetir mutación con nueva clave. Definir retención, resultados terminales, tombstones, reintentos y recuperación de intención expirada con Byron; no autorizar retry tardío ciego. No crear TTL que pueda convertir una intención anterior en nueva reserva sin política aprobada.

## Fechas, históricos y alcance

`serviceDate` ISO, `departureLocalTime` HH:mm, `timeZoneId` IANA piloto America/Mexico_City, `departureAtUtc` UTC Z calculado por servidor. Rechazar horas ambiguas/inexistentes; llegada, horizonte, múltiples ocurrencias al mismo instante, cambios de zona y generación automática pendientes. Capacity >=1, availableSeats >=0, availableSeats <= capacity, seats entero positivo; límites máximos pendientes. `bookingEnabled` derivado por servidor; no habilitar venta si capacidad no conciliada. No copiar routes.seats a salidas a partir de históricos ambiguos. Room 6→7: propuesta exclusivamente; FK nullable para históricos locales, sin fechas ni IDs artificiales, sin fallback destructivo ni cambio de #11/#12, sin importación a remoto como reservas confirmadas. Los DTO remotos nuevos requieren tripInstanceId no nulo.

## Puertas y riesgos

Ame: conformidad conceptual favorable y condicionada para DTO y flujos; resolver A01–A07 en la matriz conjunta (IDs, estados locales, coordenadas, encuentro/precio/vehículo/conductor, idempotencia, versión, históricos). Confirmar mapping de clases y llegada. Byron: conformidad funcional favorable con observaciones; validar diseño de transacciones, índice, idempotencia, concurrencia y política de cuenta. Ver sección 8 de la matriz conjunta. DaRa: ratificar alcance, decisiones, implementación y migración por separado. Verificar integración Vercel/Azure, automatizaciones, CI, runners y presupuesto antes de push/PR. Solo archivos documentales en rama nueva desde base oficial; no arrastrar commits Mock, no editar workflows. La validación de ejemplos se ejecutó en Linux; validador OpenAPI integral de v0.2 no disponible en este entorno. El validador integral se ejecutó posteriormente en Windows con PASS (14 positivos, 31 negativos); zona horaria NOT_RUN por datos IANA ausentes. No repetir por esta actualización documental. No se han ejecutado HTTP, MongoDB ni Room. Los 50 escenarios de matriz son candidatos NOT_RUN, no pruebas aprobadas.

Revisión posterior REC-06.2: consultar sección 8 de la matriz conjunta para correspondencia 9→11, SeatRequest, salidas coincidentes, conformidad funcional de Byron y decisiones de negocio pendientes. PR Android #13 debe mantenerse Draft; no cambia la base Backend.


## Actualización 01/12/2026 — candidato v0.3

Este README conserva el histórico v0.2. El candidato para revisión es [`openapi-recurring-v03-candidate.yaml`](openapi-recurring-v03-candidate.yaml), 14 operaciones. La sección 14 de la [matriz](matriz-conciliacion-conjunta.md) documenta las diferencias y condiciones de autorización. El YAML v0.2 y sus ejemplos/validaciones históricas permanecen intactos. Gate SDD-1 NO APROBADO.

**Actualización 12/12/2026:** El YAML lista separadamente 14 operaciones del candidato recurrente v0.3 y dos propuestas de recuperación C08 (16 `operationId` en total). Coordinación ratificó únicamente M-05 opción B para implementación experimental local. Su implementación y pruebas constan en §12.7 de la [matriz conjunta](matriz-conciliacion-conjunta.md), §15 de la [trazabilidad](../../docs/trazabilidad-recurrentes-v03.md) y la [matriz de validación](matriz-validacion.md). `Recurring:EnableTripReschedule` permanece apagada por defecto y gobierna solo PREPARED/RESCHEDULE/ACTIVATE/DISCARD; no sustituye las banderas de operaciones ordinarias. No se autoriza conexión ni Release. Esta ratificación modular no aprueba el YAML v0.3 completo ni las demás decisiones DEC.
