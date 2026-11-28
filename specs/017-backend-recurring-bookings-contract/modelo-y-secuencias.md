# Modelo candidato y diagramas

Estado: propuesta documental, no esquema físico aprobado.

```mermaid
erDiagram
  ROUTE o|--o{ PUBLISHED_ROUTE : referencia_opcional
  PUBLISHED_ROUTE ||--o{ TRIP_INSTANCE : materializa
  TRIP_INSTANCE ||--o{ BOOKING : reserva
  USER ||--o{ PUBLISHED_ROUTE : titular
  USER ||--o{ BOOKING : pasajero
```

| Entidad | Identidad y relación |
|---|---|
| Route existente | id ObjectId 24 hex; catálogo sin cambios |
| PublishedRoute | publishedRouteId opaco; catalogRouteId opcional; driverId interno; patrón, capacidad por defecto, versión |
| TripInstance | tripInstanceId opaco estable; publishedRouteId requerido; fecha, hora, zona, instante, capacidad, saldo, estado, versión |
| Booking | bookingId opaco; tripInstanceId requerido en remoto; passengerId interno desde JWT; seats y estado |
| Registro idempotente candidato | actor + clave, fingerprint y resultado durable; retención pendiente |

```mermaid
stateDiagram-v2
  [*] --> PUBLISHED
  PUBLISHED --> INACTIVE : politica pendiente
```
```mermaid
stateDiagram-v2
  [*] --> SCHEDULED
  SCHEDULED --> CANCELLED : politica pendiente
  SCHEDULED --> COMPLETED : politica pendiente
```
```mermaid
stateDiagram-v2
  [*] --> CONFIRMED : commit confirmado
  CONFIRMED --> CANCELLED : cancelacion atomica autorizada
  CANCELLED --> [*]
```
La nueva reserva después de cancelar tiene nueva identidad; no transiciona CANCELLED a CONFIRMED. Los estados de salida/publicación se leen; sus transiciones no se exponen en PATCH v0.2. Intención local PENDING_SYNC o RESULT_UNKNOWN separada del estado remoto. Si la respuesta inequívoca rechaza, presentar error; si se pierde respuesta, conservar clave y resolver.

```mermaid
sequenceDiagram
  participant A as Android
  participant B as Backend
  participant M as MongoDB
  A->>B: Escritura + JWT + Idempotency-Key
  B->>B: Autenticar y autorizar
  B->>M: Buscar resultado durable de actor y clave
  alt Replay permitido
    M-->>B: Resultado original
    B-->>A: Replay; consultar estado vigente
  else Intencion nueva
    B->>M: Transaccion: validar saldo, version y estado
    B->>M: Mutacion condicional + reserva unica + resultado
    alt Commit confirmado
      B-->>A: 201 / 200 / 204
    else Conflicto definitivo
      B-->>A: 409; sin mutacion parcial
    else Commit incierto
      B->>M: Resolver resultado o reintentar commit
      B-->>A: Resultado o 503 recuperable
    end
  end
```

En cancelación, transición condicional CONFIRMED→CANCELLED y restitución en la misma salida, una sola vez. En edición, versión y ocupación se comprueban en la transacción de la salida. No implementar hasta aprobación.
