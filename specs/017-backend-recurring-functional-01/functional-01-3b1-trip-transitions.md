# FUNCTIONAL-01.3B1 — Edición, cancelación sin reservas y reprogramación aislada

Base: 604c4fb0c0e651960cf7c83572085d15093176f3 (PR #21).

PATCH y POST cancel implementados para salidas sintéticas sin reservas activas. PREPARED no reserva capacidad ni es visible a terceros. La original se cancela con enlace persistente, luego se activa la sustituta con nueva clave y validación de guardas. No se reabre la original. Se conserva historia; no se permite duplicar ocurrencia ni ignorar otras salidas. Candidato: preparación máxima 24h y activación antes de T-10; ocurrencia distinta. La cancelación con asientos ocupados falla cerrada hasta integrar reservas y eventos. Sin transferencia automática. Sin nueva operación contractual. Requiere aún prueba de commits ambiguos reales, revocación atómica, reconciliación de reservas y revisión de seguridad. No Program.cs ni registro conectado.

La prueba previa de PREPARED deshabilitado se sustituye por original inexistente sin reclamo. Se agregan seis casos; no se contabiliza de nuevo la regresión de nueve.

## Evidencia local

- 15/15 pruebas HTTP y aislamiento aprobadas, sin omisiones.
- TRX SHA-256: `D42461377ACAC69A0D6AE12AF7B99C3376A280000FCB1EE31BA9C9386B64204B`.
- Base 3A; 268 casos acumulados anteriores; seis casos adicionales y un caso previo actualizado. No sumar regresiones compartidas.
- CI del incremento pendiente (meta 571 .NET).
