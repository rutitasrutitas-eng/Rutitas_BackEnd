# Compatibilidad y decisiones — estado de revisión

| ID | Acuerdo/propuesta | Estado | Responsable pendiente |
|---|---|---|---|
| D01 | Catálogo Route separado de PublishedRoute, salida y reserva | Conformidad bilateral / separación salida ratificada | Validar campos exactos de clases |
| D02 | RouteTemplate ↔ catálogo; RideOffer ↔ publicación; routes/RouteEntity local representa publicación según matriz recibida | Hipótesis, no equivalencia de clases probada | Ame |
| D03 | IDs locales Room separados de IDs remotos opacos; mapping por cuenta y recurso | Conformidad bilateral; mapping persistente solicitado por Ame y aceptado por DaRa para conciliación (A01); formato y ciclo pendientes | Ame / Byron |
| D04 | trip_instances.id local ↔ TripInstance.tripInstanceId remoto por mapping, no igualdad automática | Concepto ratificado; mapping candidato | Ame |
| D05 | days, recurring ↔ patrón, timeZoneId, hora local y UTC Z | Candidato; llegada y reglas zona pendientes | Ame / DaRa |
| D06 | Capacidad y disponibilidad independiente; no bajar debajo de ocupación | Ratificado / conformidad bilateral | Byron conforme con invariantes; mecanismo pendiente |
| D07 | BookingEntity.ownerUserId ↔ passengerId interno, JWT sub; seats; tripInstanceId | Candidato, autenticación ratificada conceptualmente | Ame / Byron |
| D08 | PENDING_SYNC / RESULT_UNKNOWN local, CONFIRMED / CANCELLED remoto | Conformidad conceptual de separación local/remoto; retención remota PENDING pendiente de decisión de DaRa; Byron no recomienda introducirla sin esa decisión (A02) | Ame / Byron |
| D09 | Cuatro nuevas escrituras; PATCH conservador, expectedVersion, scope mine | Aceptadas para revisión; UX de conflicto solicitada por Ame (A06); semántica específica no ratificada | Ame / DaRa |
| D10 | Índice único activo y transacciones con saldo/resultado; última plaza y cancelación única | Invariantes ratificadas y conformidad funcional favorable; mecanismo candidato | Byron |
| D11 | Idempotency-Key actor+clave y fingerprint de método/ruta/payload/version | Propuesta v0.2; Ame solicita almacenamiento persistente y reconciliación (A05); Byron favorable al principio; retención y recuperación pendientes | Byron |
| D12 | Problem.code y 6 conflictos nuevos; 403 permiso funcional /404 ajeno | Candidato | Ame / Byron |
| D13 | Legacy nullable local; no fechas, IDs, saldo ni estado artificiales | Preservación ratificada; migración pendiente | Ame / DaRa |
| D14 | Backend fuente de verdad conectado | Ratificado | Detalle de sync y reconciliación |
| D15 | Generación, horizonte, cancelación y reprogramación de salida, modificaciones de geometría | Abierto, excluido de implementación | Equipo |

La correspondencia se basa en los tres documentos de Ame y su respuesta posterior, no en revisión directa del código Android. La regresión Android-005 permanece independiente. Existe conformidad tripartita de principios con observaciones; no aprobación definitiva ni autorización de implementación.

**Actualización M-05 (2026-12-12):** DaRa ratificó únicamente la semántica experimental local de reprogramación opción B registrada en la sección 12.7 de `matriz-conciliacion-conjunta.md`. D15 continúa abierto para aprobación integral del contrato/producto, entornos conectados y Release; no se amplía su estado global por esta ratificación modular.

## Criterios de aceptación documental

- 11 operaciones, 17 esquemas, autenticación y errores declarados; DTO de escritura estrictos y sin propietario/saldo manipulable.
- Matriz REC-01 a REC-50, todos NOT_RUN; futuras pruebas de MongoDB y Room aislados.
- Verificar estructura, referencias, positivos y negativos; ejecutar validador integral OpenAPI v0.2 antes de publicación.
- Resolver o registrar explícitamente desacuerdos; ninguna afirmación de compatibilidad funcional sin pruebas.
- Documentar preflight externo y presupuesto, separar publicación de código y documentación, PR Draft sin merge.

Observaciones A01–A07: consultar la sección 7 de `matriz-conciliacion-conjunta.md`, incluida la brecha de coordenadas y datos de encuentro, precio, vehículo y conductor. Conformidad de Ame y Byron condicionada; no existe aprobación definitiva. Ver sección 8 de la matriz conjunta. No se modifica OpenAPI v0.2.

REC-06.2: consultar sección 8 de la matriz conjunta para decisiones B01–B08. Las 9 operaciones lógicas Android corresponden a 9 de las 11 HTTP candidatas; creación y edición de salida son las dos adicionales. SeatRequest separado de Booking; semántica y retención pendientes de DaRa.
