# Candidato: recuperación C08-R1/R2 (`e01c92f`)

**Proyecto:** Rutitas Backend.
**Rama:** `feature/c08-recovery-impl` (derivada de `feature/c08-recovery@8fe35db`).
**Commit de código y pruebas:** `e01c92fb044cc3e97a540e867d15999cdad9d3af` (`feat(idempotency): add C08 credential recovery and durable result query`), 09/12/2026.
**Contrato de referencia:** `specs/017-backend-recurring-bookings-contract/openapi-recurring-v03-candidate.yaml` (candidato, `x-status: PROPOSED_UNRATIFIED`, Gate SDD-1 NO APROBADO).
**Estado:** decisión=`propuesto`; ejecución=`implementado` (local); verificación=`aprobada` (local, 969/969); tipo=`experimental`. Sin push, merge, despliegue, Azure ni proveedores reales.

## 1. Alcance implementado

Dos lecturas nuevas, cada una con su propia bandera apagada por defecto:

| ID | Operación | Método y ruta (`/api/v1`) | Bandera | Rate limit |
|---|---|---|---|---|
| C08-R1 | `recoverIdempotencyKeyCandidate` | `GET /idempotency/keys/{intentId}` | `Recurring:EnableIdempotencyKeyRecovery` | `idempotency-recovery` (30/min por `sub`) |
| C08-R2 | `getIdempotencyOperationResultCandidate` | `GET /idempotency/operations/{intentId}` | `Recurring:EnableIdempotencyResultQuery` | `idempotency-recovery` (30/min por `sub`) |

Guardas comunes:

- JWT obligatorio; la cuenta se toma del claim `sub` y la búsqueda se limita a `(account, environment, intentId)`.
- `intentId` debe ser UUID en formato `D`; consultas extra devuelven `400 INVALID_REQUEST`.
- Respuesta `Cache-Control: no-store`; la credencial nunca se registra en URL ni en logs.
- `404 NOT_FOUND` si la bandera está apagada o la intención no existe para esa cuenta.
- `503 TEMPORARILY_UNAVAILABLE` si falta el secreto, falla Mongo o el recibo es inconsistente.
- Ninguna operación crea intención, reemite/rota credencial, repite la mutación, altera capacidad o extiende la admisión.

## 2. Comportamiento de recuperación

R1 reconstruye la credencial a partir de los parámetros inmutables persistidos (`operation`, `resource`, `fingerprint`), la deriva con `Recurring:IdempotencyKeySecret` y exige que el digesto coincida en tiempo constante. Devuelve el `IdempotencyIssueResult` original, incluida la misma `admissionExpiresAtUtc`.

R2 deriva el `mutationIntentId` desde la credencial reproducida, busca el recibo terminal ya escrito por la mutación y devuelve:

| Situación | Respuesta |
|---|---|
| Recibo terminal dentro de 7 días | `200` con `COMPLETED` o `REJECTED` |
| Sin recibo terminal | `409 IDEMPOTENCY_RESULT_UNRESOLVED` |
| Más de una credencial para la misma intención | `409 IDEMPOTENCY_INTENT_AMBIGUOUS` |
| Digesto alterado o secreto rotado | `409 IDEMPOTENCY_CREDENTIAL_UNAVAILABLE` |
| Recibo fuera de la ventana de 7 días | `409 IDEMPOTENCY_RESULT_UNAVAILABLE` |

Los recibos de creación de publicación/viaje no guardan `status`; se interpretan como `201` según el contrato de escritura. Las cancelaciones usan `204`.

## 3. Decisiones aún abiertas

- Nombres definitivos del DTO `IdempotencyOperationResult` y de los estados `COMPLETED`/`REJECTED`/`UNRESOLVED` (Ame/Uli).
- Índice único `(account, environment, intentId)` en credenciales: hoy no existe; la recuperación falla cerrada ante duplicados.
- Retención de credenciales y recibos después de la purga; búsqueda durable más allá de 7 días.
- Rotación y custodia del secreto de idempotencia.
- Ratificación del contrato v0.3 y de las dos rutas; Gate SDD-1 sigue **NO APROBADO**.

## 4. Evidencia de la corrida final

TRX originales en `test-results/c08-recovery-e01c92f/`, generados en Release sobre `e01c92f`:

| Suite | Total | Aprobadas | Fallidas | Omitidas | SHA-256 del TRX |
|---|---:|---:|---:|---:|---|
| Architecture | 2 | 2 | 0 | 0 | `E57DA6D8A14B1ACF42FACAA736487C07440A631E25EF658EC46EC64CB77BD039` |
| Contract | 9 | 9 | 0 | 0 | `914CCD12A03D6E4DA4A3F67B10FCF3A2A11A15F854F86D86149B68809B96CF37` |
| Unit | 478 | 478 | 0 | 0 | `51C5D5B6D1ECB090C41E1A7CA3A9FB0A2137FBD5822AFC75430C809F5DFE57FC` |
| Security | 26 | 26 | 0 | 0 | `203333A02EAC150824FD16033A5213F0919528428E8432EDC8060D7250959848` |
| Integration | 454 | 454 | 0 | 0 | `A217F88CA01A5CC58E231845F1BA61F24EA17AC4EE65349DB108BF0E91C90C4B` |
| **Total** | **969** | **969** | **0** | **0** | — |

Pruebas nuevas: `IdempotencyRecoveryRulesTests` (15 casos unitarios) e `IdempotencyRecoveryProductHttpTests` (3 casos HTTP: recuperación sin repetir mutación, fallo cerrado ante ambigüedad/alteración/expiración, y banderas apagadas por defecto).

Incidente de laboratorio corregido antes de la corrida final: los nombres de base de datos de prueba superaban el límite de 63 caracteres de MongoDB; se acortaron los prefijos. No fue un defecto del código de producto.

## 5. Conteos

- Endpoints del runtime normal: **39** (37 previos + 2 recuperaciones).
- Operaciones recurrentes de producto: **14/14**.
- Operaciones C08 implementadas: **3/3** (emisión, R1 y R2), todas candidatas.
- Operaciones habilitadas por defecto: **0**.
- Operaciones ratificadas: **0**.
- Desplegadas en Azure con estas rutas: **0**.
- Proveedores reales acreditados: **0**.

## 6. Reproducción

```powershell
# Réplicas locales (equivalente a .github/workflows/ci.yml)
docker run -d --rm --name rutitas-delete001-ci -p 127.0.0.1:27018:27017 mongo:7.0 --replSet rs0 --bind_ip_all
docker exec rutitas-delete001-ci mongosh --quiet --eval "rs.initiate({_id:'rs0',members:[{_id:0,host:'localhost:27017'}]})"

docker run -d --rm --name rutitas-authrev019a-ci -p 127.0.0.1:27032:27017 mongo:7.0 --replSet rs000000000001 --bind_ip_all
docker exec rutitas-authrev019a-ci mongosh --quiet --eval "rs.initiate({_id:'rs000000000001',members:[{_id:0,host:'localhost:27017'}]})"

# Las dos variables también están en Rutitas.Api/tests/Rutitas.IntegrationTests/c08-recovery.runsettings
$env:RUTITAS_DELETE001_TEST_MONGO = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0"
$env:RUTITAS_AUTHREV019A_MONGO = "mongodb://127.0.0.1:27032/?directConnection=true&replicaSet=rs000000000001"

dotnet test Rutitas.Api/tests/Rutitas.ArchitectureTests/Rutitas.ArchitectureTests.csproj -c Release --logger "trx;LogFileName=architecture.trx" --results-directory test-results/c08-recovery-e01c92f --collect:"XPlat Code Coverage"
dotnet test Rutitas.Api/tests/Rutitas.ContractTests/Rutitas.ContractTests.csproj -c Release --logger "trx;LogFileName=contract.trx" --results-directory test-results/c08-recovery-e01c92f --collect:"XPlat Code Coverage"
dotnet test Rutitas.Api/tests/Rutitas.UnitTests/Rutitas.UnitTests.csproj -c Release --logger "trx;LogFileName=unit.trx" --results-directory test-results/c08-recovery-e01c92f --collect:"XPlat Code Coverage"
dotnet test Rutitas.Api/tests/Rutitas.SecurityTests/Rutitas.SecurityTests.csproj -c Release --logger "trx;LogFileName=security.trx" --results-directory test-results/c08-recovery-e01c92f --collect:"XPlat Code Coverage"
dotnet test Rutitas.Api/tests/Rutitas.IntegrationTests/Rutitas.IntegrationTests.csproj -c Release --settings Rutitas.Api/tests/Rutitas.IntegrationTests/c08-recovery.runsettings --logger "trx;LogFileName=integration.trx" --results-directory test-results/c08-recovery-e01c92f --collect:"XPlat Code Coverage"
```

## 7. Límites

- `test-results/` y `deliverables/` siguen sin versionar, igual que en los incrementos anteriores; los TRX quedan en disco y sus hashes constan aquí.
- `opencode.json` se preservó sin commit.
- Sin push, merge, despliegue, Azure, proveedores reales ni cambios de infraestructura.
