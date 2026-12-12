# Matriz candidata de aceptación

Todos los escenarios son NOT_RUN. No son pruebas ejecutadas ni autorización de implementación.

| ID | Escenario | Resultado esperado | Estado |
|---|---|---|---|
| REC-01 | Reserva válida | 201; una reserva, un descuento | NOT_RUN |
| REC-02 | Duplicada activa misma salida | 409 DUPLICATE_ACTIVE_BOOKING; saldo intacto | NOT_RUN |
| REC-03 | Mismo pasajero otra salida misma oferta | 201 si hay saldo | NOT_RUN |
| REC-04 | Dos pasajeros misma salida | Confirmar hasta capacidad | NOT_RUN |
| REC-05 | Dos solicitudes concurrentes mismo pasajero, claves distintas | Una confirmación, una 409, un descuento | NOT_RUN |
| REC-06 | Último asiento dos pasajeros | Una 201, una 409, saldo cero | NOT_RUN |
| REC-07 | Cancelar y repetir | 204 ambas; una devolución | NOT_RUN |
| REC-08 | Reservar tras cancelar con clave nueva | 201 si disponible; nuevo bookingId | NOT_RUN |
| REC-09 | Fallo entre descuento e inserción | Rollback de todo | NOT_RUN |
| REC-10 | Respuesta perdida después de commit | Misma clave recupera resultado sin doble descuento | NOT_RUN |
| REC-11 | Lectura/cancelación de reserva ajena | 404 sin filtrar existencia | NOT_RUN |
| REC-12 | JWT inválido/revocado/ausente | 401; ninguna escritura | NOT_RUN |
| REC-13 | Seats cero, negativo, mayor al saldo o no entero | 400 o 409 según causa; sin escrituras | NOT_RUN |
| REC-14 | Salida vencida, cancelada, completada, no conciliada o inexistente | 409 o 404; sin escrituras | NOT_RUN |
| REC-15 | Fecha/zona/instante incoherentes | Rechazo de configuración | NOT_RUN |
| REC-16 | Generación repetida de ocurrencia | Una salida por identidad ratificada | NOT_RUN |
| REC-17 | Reinicio de app/servidor | Consistencia; recuperar intención sin duplicidad | NOT_RUN |
| REC-18 | Migración con #11 y #12 | Registros originales intactos; sin relaciones artificiales | NOT_RUN |
| REC-19 | Capacidad histórica no conciliada | Bloquear nuevas reservas | NOT_RUN |
| REC-20 | Regresión de GET /routes y /routes/{id} | Contrato original intacto | NOT_RUN |
| REC-21 | Misma clave y fingerprint distinto | 409 IDEMPOTENCY_KEY_REUSED | NOT_RUN |
| REC-22 | Misma clave simultánea | Una mutación; replay o resultado recuperable | NOT_RUN |
| REC-23 | Commit incierto | Conciliar resultado durable sin duplicar | NOT_RUN |
| REC-24 | Cancelaciones simultáneas | Una devolución | NOT_RUN |
| REC-25 | Reserva y cierre de salida concurrentes | Orden consistente; no confirmar después de cierre | NOT_RUN |
| REC-26 | Cuenta pendiente de eliminación | Sin nuevas reservas; política de existentes ratificada | NOT_RUN |
| REC-27 | Conductor consulta salida de otro conductor | 404; no filtrar datos | NOT_RUN |
| REC-28 | Intento offline conectado | Estado pendiente; no confirmación local autoritativa | NOT_RUN |
| REC-29 | Recurrencia: fecha distinta y mismo horario | Identidades distintas y capacidad independiente | NOT_RUN |
| REC-30 | Desfase de zona/horario en cliente | Servidor conserva fecha civil coherente | NOT_RUN |
| REC-31 | Migración Room desde versiones soportadas | Integridad de datos, índices y FK | NOT_RUN |
| REC-32 | Reintento posterior al plazo de idempotencia | Política ratificada; sin mutación duplicada | NOT_RUN |


## Casos adicionales v0.2 — NOT_RUN

| ID | Escenario | Resultado esperado | Estado |
|---|---|---|---|
| REC-33 | Publicacion por conductor elegible | 201; titular derivado de sub | NOT_RUN |
| REC-34 | Actor no elegible o edicion ajena | 403 o 404; sin mutacion | NOT_RUN |
| REC-35 | Editar patron de recurrencia | 200; no modifica salidas existentes | NOT_RUN |
| REC-36 | Edicion con version obsoleta | 409 VERSION_CONFLICT | NOT_RUN |
| REC-37 | Crear salida futura valida | 201; capacidad independiente | NOT_RUN |
| REC-38 | Alta repetida misma ocurrencia con clave distinta | 409 DUPLICATE_TRIP_OCCURRENCE segun politica candidata | NOT_RUN |
| REC-39 | Reducir capacidad bajo ocupacion | 409 CAPACITY_BELOW_OCCUPIED | NOT_RUN |
| REC-40 | Editar horario de salida reservada | 409 TRIP_HAS_ACTIVE_BOOKINGS | NOT_RUN |
| REC-41 | Editar capacidad y reserva concurrentes | Orden transaccional; no sobreventa | NOT_RUN |
| REC-42 | Reintento de alta o edicion con misma clave | Mismo resultado, una mutacion | NOT_RUN |
| REC-43 | Reuso de clave en otro recurso | 409 IDEMPOTENCY_KEY_REUSED | NOT_RUN |
| REC-44 | Historicos no conciliados | No habilitar venta; sin recalculo automatico | NOT_RUN |
| REC-45 | Consulta scope mine | Solo publicaciones propias incluso inactivas | NOT_RUN |
| REC-46 | Resultado de commit incierto | Conservar clave, no confirmar ni rechazar prematuramente | NOT_RUN |
| REC-47 | PENDING_SYNC local | No estado remoto ni retencion de asiento | NOT_RUN |
| REC-48 | Cancelacion o reprogramacion de salida | No disponible en PATCH candidato; politica pendiente | NOT_RUN |
| REC-49 | Edicion de zona o geometria | 400; no mutacion hasta politica | NOT_RUN |
| REC-50 | Mapping de IDs Room | Sin fusion entre cuentas ni IDs remotos artificiales | NOT_RUN |

## M-05 — verificación experimental local, 2026-12-12

Esta tabla registra el delta ratificado por Coordinación; no cambia el conteo ni el estado de REC-01…50 como matriz integral. Todas las pruebas usaron cuentas/recursos sintéticos y MongoDB 7 desechable en loopback (`rs0`, tmpfs). No es validación en Testing, Azure o Release.

| ID M05 | Comprobación | Evidencia local | Resultado |
|---|---|---|---|
| M05-01 | PREPARED ligado al mismo titular/publicación, no visible ni reservable; replay conserva respuesta histórica | `TripCreationProductHttpTests.RescheduleCancelsOriginalAtomicallyAndActivatesReplacementWithoutTransferringBookings` | PASS_LOCAL |
| M05-02 | Fallo transaccional inducido al grabar evento de cancelación no deja original ni reserva parcialmente cambiados; misma intención termina al retirar conflicto sintético | misma prueba; fixture de evento aislado | PASS_LOCAL |
| M05-03 | RESCHEDULE cancela reservas activas, conserva snapshot aceptado e historial, no transfiere reservas | misma prueba | PASS_LOCAL |
| M05-04 | ACTIVATE requiere original cancelada y vínculo; revalida conflicto; al fallar conserva PREPARED, permite nuevo intento y no reactiva original | `TripCreationProductHttpTests.ActivationRevalidatesConflictsAndCanRetryWithANewIntentOrDiscard` | PASS_LOCAL |
| M05-05 | DISCARD solo cambia el reemplazo preparado y no altera el original | misma prueba | PASS_LOCAL |
| M05-06 | Dos activaciones concurrentes producen una única transición; segunda recibe VERSION_CONFLICT | `TripCreationProductHttpTests.ConcurrentActivationHasOneWinnerAndNeverReactivatesTheOriginal` | PASS_LOCAL |
| M05-07 | Recurring:EnableTripReschedule ausente mantiene PREPARED, ACTIVATE y RESCHEDULE cerrados, aun con otros flags de escritura activos en el fixture | `TripCreationProductHttpTests.RescheduleRemainsDisabledByDefaultEvenWhenOtherWriteGatesAreEnabled` | PASS_LOCAL |

TRX unitarias: `Rutitas.Api/tests/Rutitas.UnitTests/TestResults/M05-unit-final.trx` (505/505). TRX HTTP focal: `Rutitas.Api/tests/Rutitas.IntegrationTests/TestResults/M05-http-final.trx` (8/8: 6 TripCreation y 2 RecurringWrites). Los resultados brutos de Visual Studio incluyen metadatos del equipo local y no se distribuyen; la matriz es el resumen sanitizado. REC-48 permanece NOT_RUN en su criterio integral histórico.
