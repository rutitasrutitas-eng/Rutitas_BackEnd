# FUNCTIONAL-01.4 — Isolated booking HTTP and full cancellation

Base: 5283701873cc7a1f891adb4a511f2a6f13a6267d (PR #21).

- Four candidate operations: create booking, own page, driver page, cancel without body (204). Reuse C08 and the trip transaction; immutable accepted snapshot and exact capacity CAS. Unique partial index for active passenger/trip.
- Full trip cancellation reconciles active booking count and seats, updates trip, cancels active rows, records events and terminal evidence in the same transaction. No notification delivery or automatic transfer. Schedule release is represented by CANCELLED status.
- Eight additional HTTP cases; existing inconsistent-seat test now expects historical-capacity error. 15 previous trip cases retained (one updated); no duplicate counts.
- TestServer only, no Program or product registration, ephemeral signing keys, finite synthetic actor policy. No retention/purge integration, external telemetry, distributed limiter or actual revocation transaction. Driver active projection fails closed for revoked passengers. No definitive real ambiguous commit or production authorization evidence. Partial snapshots capped at 1000 rows; not product pagination. Existing candidate reprogramming limits unchanged.
- REC/DELTA/BYRON official NOT_RUN, SDD-1 NO APROBADO. No real data, Azure, Atlas, deploy, or connected product writes.

## Evidencia local

- 23/23 pruebas focalizadas aprobadas.
- TRX SHA-256: `BC8FB3987B3367D3BBF72F9C244754699D1EE70CE30D63FC354168F450669615`.
- Ocho casos nuevos; 15 previos (uno actualizado), 282 acumulados sin duplicar regresiones.
