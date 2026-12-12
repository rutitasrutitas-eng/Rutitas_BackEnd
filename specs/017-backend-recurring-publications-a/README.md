# Módulo A — Publicaciones, incremento aislado A01

Referencia contractual: PR #12, commit `41ce2b8965524085b19c4928f99bd761d90bb5b5`, `openapi-recurring-v03-candidate.yaml`, SHA256 `31689E1CA9E6E28DE7743B7A86A01A2C4B6F11C5E125F6C7B139F2C81A109DEA` (archivo generado LF). Base de código `ffe93e73381a556ba0ffff48172599fbfd4f51ce`. Rama independiente para evitar duplicar la matriz y contrato del PR #12.

Implementa lógica de aplicación aislada para list/get/create/update; no son cuatro endpoints HTTP disponibles. DTO candidatos, entidad separada de Route, puertos de persistencia y autoridad, validación, proyecciones VISIBLE/OWNER y CAS. No genera salidas ni toca reservas, Mongo, Azure, Program.cs, DI o datos reales. El repositorio y autoridad sintéticos existen exclusivamente en UnitTests. No se habilitan escrituras conectadas. La prueba concurrente valida CAS en memoria, no atomicidad MongoDB ni C08.

Pendientes antes de conectar: adaptador de autoridad real (cuenta, conductor, vehículo, catálogo, ubicaciones y visibilidad), consultas paginadas acotadas y CAS Mongo transaccional con guardas de autorización, DTO HTTP estrictos (campos requeridos, duplicados, null explícito y desconocidos), JWT, Problem y rate limiting, no-store, C08 y validación oficial. La lista de campos editables depende del estado y del puerto de autoridad; su exactitud requiere un adaptador real. Las lecturas del prototipo no acreditan revocación concurrente. La política de días no recurrentes, zona piloto y espera mínima sigue candidata conforme al contrato. Ninguna coordenada se considera verificada por rango; la autoridad real es obligatoria. Sin adaptador real, no registrar controlador ni DI.

Pruebas: `dotnet test Rutitas.Api/tests/Rutitas.UnitTests/Rutitas.UnitTests.csproj -c Release --filter FullyQualifiedName~RecurringPublicationTests`. Registrar resultado real y TRX fuera del repositorio. No se declaran resultados hasta ejecutar. REC/DELTA/BYRON oficiales NOT_RUN. Gate SDD-1 NO APROBADO. Sin merge, despliegue, migración, consumo Azure, cambios Android ni costos adicionales. #11/#12 intactas por alcance; E23/E26/E27 excluidas.

## A02 — Frontera HTTP y MongoDB experimental

A01: 21/21 pruebas unitarias reportadas por ejecución local del 01/12/2026, TRX `Module-A01.trx`; no aceptación oficial. A02 añade parser JSON estricto, controlador `[NonController]` con POST/PATCH bloqueados (503), adaptador MongoDB no registrado restringido a base sintética loopback y pruebas nuevas. La persistencia usa documento con identidad/propietario/versión y payload JSON experimental; no es esquema productivo. CAS atómico de un documento; no prueba transacción de autorización ni C08. Snapshot acotado a 1000, falla cerrado sobre límite; no consulta paginada productiva. No se habilita ninguna ruta, DI, servicio conectado ni recurso real. Prueba Mongo exige rs0 local y crea/elimina exclusivamente base GUID propia. A02 pendiente de resultados de ejecución. No registrar controlador hasta verificar autenticación real, autorización vigente, rate limit, binding/errores, consulta acotada e idempotencia para escrituras. REC/DELTA/BYRON NOT_RUN; Gate SDD-1 NO APROBADO.

## A01 + A02 - Resultado local 01/12/2026

- Module-A02-Unit.trx: 33/33 PASS. SHA256: 93421666AFAA3D08294E6DA0F582923DAAE1EDAD2403E5F6CF0220A4D7935F9D
- Module-A02-Mongo.trx: 1/1 PASS. SHA256: 177DB8EED14F529C9BA273A3262B2486D7FFD206E752ECAEF6F6AF2445EE7941

Total: 34/34 pruebas aprobadas.
Compilacion Release .NET 10 satisfactoria.
Persistencia MongoDB sintetica local y CAS verificados.
Controlador no registrado; escrituras HTTP bloqueadas.
Sin conexion a datos reales.
Idempotencia C08 y autorizacion real pendientes.
REC / DELTA / BYRON oficiales: NOT_RUN.
Gate SDD-1 global: NO APROBADO.


## A03 - HTTP read boundary candidate

TestServer exposes only IsolatedPublicationsController inside a synthetic test host.
The product MVC registration, Program.cs and data sources remain unchanged.
The lab uses ephemeral JWT signing keys, synthetic accounts and a read-only fixture.
It exercises JSON projections, pagination, malformed queries, visibility, JWT checks
and disabled POST/PATCH. Duplicate query values are rejected as a candidate rule.
This does not certify product JWT/session revocation, Mongo query scalability,
production authorization, proxy/cache behavior or official acceptance.
No connected writes; no real data; REC/DELTA/BYRON NOT_RUN.
Gate SDD-1 global: NO APROBADO. Test results pending execution.

## A03 - Evidencia final 01/12/2026

- A03-Final-HTTP.trx: 20/20 PASS. SHA256: 639E43102D3E696A5D23EECD8A784D5310EBC7B5071B2E0E5FC94F3CA285A411
- A03-Final-Unit.trx: 33/33 PASS. SHA256: B803DAA6B013F20C20DEFE4A4B1A7A4B6911FDBDC1E4B6C6FCD67F7BF75EB13B

Regresion actual: 53/53 PASS.
Integracion MongoDB anterior A02: 1/1 PASS.
Cobertura acumulada de casos locales A01-A03: 54.
Servidor HTTP exclusivamente de pruebas.
Sin registro HTTP en el producto.
Escrituras conectadas deshabilitadas.
REC/DELTA/BYRON oficiales: NOT_RUN.
Gate SDD-1 global: NO APROBADO.
