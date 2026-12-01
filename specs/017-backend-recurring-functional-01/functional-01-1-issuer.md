# FUNCTIONAL-01.1 — Emisor HTTP aislado

Alcance autorizado: POST /api/v1/idempotency/keys, OpenAPI v0.3 candidato.
Base: 75f10b95633d0a04a63eba5bdff8bf7ff74aa15a. PR #21 Draft.

- Controlador NonController; descubrimiento explícito únicamente en TestServer Testing. No cambios en Program.cs ni DI del producto.
- JWT sintético firmado con clave de prueba independiente de HMAC de idempotencia. Actor desde sub único y política sintética de acceso por operación y recurso.
- JSON estricto, máximo de cuerpo candidato 4096 bytes, UUID, campo resourceId condicional, fingerprint de 64 hex minúsculas; rechazo de duplicados, campos no reconocidos y query.
- Límite candidato local 10 solicitudes/minuto/actor, no ratificación de política productiva.
- Reutiliza C08: persistencia mayoría antes de emisión; reenvío conserva credencial y fechas; conflicto si cambia vinculación, expiración no renueva, falla cerrada por clave revocada o resultado incierto. Respuesta no-store y fechas UTC Z.
- Mongo local rs0, base GUID sintética propia, sin escritura en colecciones del producto. Sin purga automática en este laboratorio. Las claves efímeras viven solo durante el host de pruebas.
- Revalidación de autoridad antes y después de emitir; no representa revocación concurrente atómica real, ni integración DELETE-001. No autoriza ejecutar operaciones de negocio.
- No prueba pérdida real de acknowledgement de Mongo, custodia persistente, compatibilidad Kotlin, logging de todos los proveedores ni recuperación tras reinicio del host. No se habilita servidor de red para Android en este incremento. Pendientes los adaptadores de autoridad persistente y host experimental completo.
- No datos reales, Azure, Atlas, despliegue ni merge. Gate SDD-1 NO APROBADO; REC/DELTA/BYRON NOT_RUN.

## Evidencia local

- 20/20 pruebas HTTP y aislamiento aprobadas, sin omisiones.
- TRX SHA-256: `681B8B18AD89F1011347F127500108422EFB89771AD49191EE528C6C45657143`.
- Base CI #97: 528 pruebas .NET, no sumar regresiones compartidas.
- CI del incremento pendiente (meta 548 .NET).
