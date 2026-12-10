# FUNCTIONAL-01.2 — Publicaciones HTTP transaccionales

Base `5662085f1f691cbb88d07d52b5eb7f715f86deef`. PR #21 Draft. OpenAPI v0.3 candidato.

- Cuatro operaciones GET lista/detalle, POST y PATCH en TestServer Testing. Controlador NonController, sin cambios en Program.cs. Reutiliza PublicationService, PublicationJsonInput y emisor HTTP C08.
- MongoDB local rs0, una base GUID sintética compartida con C08, repositorio limitado a 1000 filas, proyecciones OWNER/VISIBLE, CAS de version. Colecciones precreadas por el laboratorio. Las escrituras requieren sesión transaccional.
- Credencial vinculada al cuerpo canónico real, actor y recurso. Claim previo al negocio; publicación y resultado seguro más evidencia TERMINAL en una transacción snapshot/majority. El replay devuelve el resultado histórico con Idempotency-Replayed y no-store; ausencia del resultado no prueba no ejecución. Rechazos de validación de negocio 400 y conflictos 409 se conservan como resultados terminales; otros fallos dejan reclamo irresuelto si procede.
- Política de autorización sintética, revisión actual antes y después de mutar; no garantía de revocación concurrente atómica ni DELETE-001. Rate limit local compartido con emisión, 10/min/actor para mutaciones, candidato no ratificado. La identidad, elegibilidad, catálogo y ubicaciones reales no se verifican. Sin claves persistentes, servidor Android, recuperación tras reinicio ni commit realmente ambiguo inducido. No purge automático.
- Aún no se implementan salidas/reservas en HTTP. No aprobación de seguridad ni aceptación oficial. Gate SDD-1 NO APROBADO; REC/DELTA/BYRON NOT_RUN. Sin datos reales, Atlas, Azure, despliegue ni merge a main.

## Evidencia local

- 14/14 pruebas HTTP y aislamiento aprobadas, sin omisiones.
- TRX SHA-256: `20BC03A10800F5708161027C1F40F7AAA0E57570470DF0036E20841021217936`.
- Base CI #97: 528 pruebas .NET; incremento 01.1: 20 pruebas locales. No sumar regresiones compartidas.
- CI del incremento pendiente (meta 562 .NET).
