# FUNCTIONAL-01.3A — Salidas programadas en Testing

Base: f51316ed7cc4d2fda6bc30f7487a3fc012a855a5 (PR #21, CI #99 SUCCESS).

Tres operaciones: POST y GET /published-routes/{publishedRouteId}/trips; GET /trips/{tripInstanceId}. Se conecta el emisor, las publicaciones persistidas, las reglas B01 y el ledger C08 dentro de TestServer. No se registra el controlador en Program ni se exponen sockets.

- SCHEDULED solamente. PREPARED devuelve 503 antes de reclamar; PATCH, CANCEL y reprogramación son el siguiente incremento, no acreditados.
- Guardas de conductor/vehículo preexistentes para identidades sintéticas finitas; actualizaciones en orden ordinal en la misma transacción que la salida y el resultado terminal. Índice único de publicación y salida UTC creado por el host de pruebas. Competencia y margen de 15 minutos. No se crean guardas automáticamente.
- Fecha civil y zona piloto, horizonte de 30 días UTC candidato, recurrencia por día, precio MXN, puntos de recogida y vehículo autorizados por hechos sintéticos. Duración incluye espera conforme al criterio de laboratorio. No se generan salidas automáticamente.
- Proyecciones OWNER/VISIBLE sin identificador privado del titular ni placas. Consultas acotadas a 1000 filas y paginación con ventana civil máxima de 30 fechas. Solo salidas programadas; no se acredita capacidad de reservas reales ni conciliación histórica.
- JWT y autoridad de pruebas; límite compartido de diez solicitudes de emisión/mutación por minuto por actor. Sin custodia definitiva, revocación concurrente atómica, serialización con edición concurrente de publicación, compatibilidad DELETE-001 definitiva ni prueba de commit realmente ambiguo. No habilitar escrituras conectadas. Mantener Gate SDD-1 NO APROBADO y escenarios oficiales NOT_RUN.

## Evidencia local

- 9/9 pruebas HTTP y aislamiento aprobadas, sin omisiones.
- TRX SHA-256: `678E4E7A833D76750E9BE903659813E0D76AC49BC7B987E6A7A74CEC2093E9F4`.
- Base CI #99: SUCCESS; 259 casos recurrentes acumulados anteriores. No sumar regresiones compartidas.
- CI del incremento pendiente (meta 571 .NET).
