# Candidato: emisión de credenciales de idempotencia C08 (`f3162c3`)

**Proyecto:** Rutitas Backend.
**Rama:** `feature/recurring-writes-vehicles`.
**Commit de código y pruebas:** `f3162c3` (`feat(idempotency): issue and enforce server-side idempotency credentials`), 08/12/2026.
**Contrato de referencia:** `issueIdempotencyKeyCandidate` en `specs/017-backend-recurring-bookings-contract/openapi-recurring-v03-candidate.yaml` (candidato, Gate SDD-1 NO APROBADO).
**Estado:** implementación local y pruebas verdes; sin push, merge, despliegue ni proveedores reales.

## 1. Alcance implementado

- `POST /api/v1/idempotency/keys` en el runtime normal, protegido por JWT, rate limit y la bandera `Recurring:EnableIdempotencyIssue` (por defecto `false`).
- Cuerpo estricto: `intentId` UUID no vacío, `operation` del catálogo v0.3, `resourceId` obligatorio salvo `CREATE_PUBLICATION`, `fingerprint` hexadecimal minúscula de 64 caracteres.
- Credencial opaca determinista `rt1.<hmac-sha256>` derivada con `Recurring:IdempotencyKeySecret` (mínimo 32 caracteres); nunca se registra completa ni se persiste en claro.
- Deduplicación por cuenta, entorno e `intentId`: mismos parámetros reproducen la misma credencial y la misma admisión; parámetros distintos devuelven `409 IDEMPOTENCY_INTENT_CONFLICT`.
- Admisión de 24 horas; reemisión no la renueva. Pasada la admisión, un resultado terminal ya registrado sigue reproduciéndose sin repetir la mutación; una mutación nueva devuelve `409 IDEMPOTENCY_ADMISSION_EXPIRED`.
- Las credenciales emitidas se verifican dentro de la transacción de las escrituras: `CREATE_PUBLICATION`, `UPDATE_PUBLICATION`, `CREATE_TRIP`, `UPDATE_TRIP`, `CANCEL_TRIP`, `CREATE_BOOKING` y `CANCEL_BOOKING`. Una credencial usada con otra operación, recurso o huella devuelve `409 IDEMPOTENCY_KEY_REUSED`.
- Sin secreto configurado la emisión responde `503 TEMPORARILY_UNAVAILABLE` y no inventa claves.

## 2. Decisiones aún abiertas (no resueltas por este incremento)

- Mecanismo de firma, rotación y custodia del secreto; el valor es configuración y no se versiona.
- Revocación: no existe ruta en el contrato v0.3 y no se implementó.
- Búsqueda durable de resultado más allá de los 7 días del recibo y purga de tombstones.
- Exigir que toda clave haya sido emitida por servidor. Hoy las claves no registradas siguen admitiéndose para no romper el contrato candidato; queda como decisión de seguridad.

## 3. Evidencia

TRX en `test-results/recurrentes-c08-f3162c3/`:

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Architecture | 2 | 2 | 0 | 0 | `E7FF4AFEE558E12B423869F60ECD0881A5E42E66F4960134B4F942A62A8E9003` |
| Contract | 9 | 9 | 0 | 0 | `ED627D28FDBB142141D16736A9695B0EA4FA86070D3ACEA0900A4BA7D211DF7D` |
| Unit | 458 | 458 | 0 | 0 | `E18B9C6C276DADF7D8236C4F9B76D427713CC823AD67E42BA2EFE56698D79CD8` |
| Security | 26 | 26 | 0 | 0 | `C9D8181A3EA178B87A5A645D731AC14ED6CFB4EBAD6F04B499EFD9F94BFE87E5` |
| Integration | 445 | 445 | 0 | 0 | `2CBA1DD5B8A75E8ADE52731B011A0739D952DA913DD7B9C2C02D63F0FAC727B0` |
| **Total** | **940** | **940** | **0** | **0** | — |

Pruebas nuevas: `IdempotencyKeysProductHttpTests` (emisión, reemisión, conflicto de intención, creación idempotente, replay tras admisión, bloqueo de mutación expirada y reutilización cruzada) e `IdempotencyIssueRulesTests` (derivación determinista, validación estricta y ventana de 24 h).

## 4. Conteos

- Endpoints del runtime normal: **37**.
- Operaciones recurrentes de producto: **14/14**.
- Operaciones C08 implementadas: **1/3** (`issueIdempotencyKeyCandidate`); las dos propuestas de recuperación/reconciliación siguen siendo documentos separados no ratificados.
- Operaciones habilitadas por defecto: **0**.
- Operaciones ratificadas: **0**.
- Desplegadas en Azure con estas rutas: **0**.
