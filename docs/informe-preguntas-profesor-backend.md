# Rutitas Backend — Respuestas al cuestionario del profesor

**Fecha:** 15/12/2026 · **Candidato evaluado:** `93bf101eb144affe11bd44c2621245311edfcf81` (rama `backup/academico-m08`) · **Candidato final:** `175e15fe5cee68fd540a0f00bfdac5088846f299` = 93bf101 + endurecimiento (cabeceras OWASP, HSTS, health checks), **incorporación autorizada por Coordinación (DaRa) el 15/12 a las 13:43** · **Pipelines DevSecOps:** `7151372` en la rama `devsecops/ruta-90`, Pull Request [#31](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/31) (push autorizado por DaRa; sin merge a `main`, sin despliegue) · **Alcance:** solo Backend.
**Regla de este informe:** cada respuesta distingue lo que **está en el código** (verificable en el repositorio), lo que **reporta Infraestructura** (Ulises) y lo que **no existe**. No se presentan simulaciones como integraciones reales.

| # | Pregunta | Respuesta | Evidencia en el repositorio |
|---|---|---|---|
| 1 | Nube del proyecto | **Microsoft Azure.** | `specs/012-infraestructura-azure/`, `Dockerfile`, adaptadores Azure en `Rutitas.Infrastructure/` |
| 2 | ¿Se despliega en la nube? | **Parcialmente.** Infraestructura reportó la revisión `8b46625` en **Azure Container Apps** (08/12/2026). El candidato `93bf101` **no está desplegado**: la evaluación académica corre en un host local HTTPS (loopback) autorizado por Seguridad. El repositorio **no** contiene pipeline de despliegue. | `docs/informe-preguntas-profesor-backend.md` §5; `.github/workflows/package-release.yml` (“SIN desplegar a nube”) |
| 3 | Servicios externos fuera de la nube principal | **Sí:** **Firebase Cloud Messaging** (Google Cloud, proyecto `rutitas-f0e06`) para notificaciones; **GitHub** (código, Actions y artefactos de CI). Base de datos **MongoDB** (local en Docker para la demo; MongoDB Atlas propuesto en la spec 012, no verificado). Dentro de Azure: AI Content Safety, Azure Maps y Blob Storage (fotos privadas). | `Services/AcademicPush.cs`, `.github/workflows/ci.yml`, `specs/012-*/spec.md` |
| 4 | Porcentaje de seguridad DevSecOps | **≈ 80 %** (≈ 54 % al inicio del día). Los escáneres de seguridad **ya corren en GitHub Actions** (PR #31, todos en verde) y la IaC y el CD están definidos, pero **no desplegados**. Subió con evidencia real del 15/12: SAST Semgrep, Trivy (vulnerabilidades, secretos, Dockerfile), SBOM, DAST OWASP ZAP y cabeceras/HSTS/health checks. Sigue débil en IaC, CD y monitoreo. | Secciones A y E |
| 5 | Controles implementados y faltantes (OWASP) | Ver sección B. | Sección B |
| 6 | ¿Nivel bancario / fintech? | **No.** Faltan, entre otros: MFA, gestión de llaves en HSM/Key Vault con rotación verificada, WAF, DAST y pentest, registro de auditoría inmutable, monitoreo y alertas 24/7, IaC revisado y cumplimiento formal (PCI DSS, ISO 27001). | Sección B |
| 7 | Vulnerabilidades críticas | **No hay vulnerabilidades críticas ni altas confirmadas:** Trivy 0 vulnerabilidades y 0 secretos, Semgrep 0 hallazgos, OWASP ZAP 0 FAIL (119 reglas PASS, 1 aviso falso positivo), auditoría NuGet sin advisories, Gitleaks sin secretos reales. **Riesgos abiertos:** sin monitoreo ni alertas (OWASP A09), sin IaC ni CD automatizado, límite de login compartido por IP, Dockerfile sin HEALTHCHECK (LOW). **Limitación observada hoy:** Azure Content Safety calificó con severidad 0 una amenaza explícita (se guardó; el Backend aplicó correctamente lo que respondió el proveedor). | `docs/seguridad-gitleaks-pr21-2026-12-09.md`; evidencia `evidencia-cs-real-20261215-*.txt` |
| 8 | Herramientas DevSecOps en **CI** | **GitHub Actions** con: **Gitleaks** (historial completo), validación YAML y documental SDD, build Release, **analizadores .NET (SAST)**, **auditoría NuGet** directa y transitiva (SCA), 5 suites xUnit con TRX y **cobertura Cobertura**, pruebas de contrato OpenAPI (Python), MongoDB replica set efímero; acciones **fijadas por SHA**. Desde el 15/12 también `devsecops.yml`: **CodeQL** (`security-extended`), **Semgrep**, **Trivy** (vulnerabilidades, secretos y misconfig, bloquea HIGH/CRITICAL), **SBOM CycloneDX**, build y **escaneo de la imagen**, y **Dependabot**. Ejecutado y en verde en el PR #31. | `.github/workflows/ci.yml`; Sección E |
| 9 | Herramientas DevSecOps en **CD** | **Definido, no ejecutado:** `cd.yml` con **OIDC** (sin secretos de nube), aprobación manual del environment, imagen fijada por digest, `what-if` de Bicep y verificación `/health/ready`; `dast.yml` con OWASP ZAP contra un ambiente de pruebas. Ninguno se ha ejecutado (sin despliegue autorizado). Además, `package-release.yml` solo publica el paquete .NET como artefacto de revisión (manual, sin desplegar). El despliegue a Container Apps lo hizo Infraestructura fuera del repositorio. | `.github/workflows/package-release.yml` |
| 10 | Número de endpoints y los que no tienen spec | **42** en el runtime normal (lista exacta en `BackendHttpInventoryTests`), **+1** de laboratorio (`POST /recommendations/routes`) y **+4** de laboratorio PUSH (`/me/push-devices/{installationId}`: challenges, confirm, PUT, DELETE) = **47**. **Todos tienen spec.** Las fotos de perfil (`PUT`, `GET` y `DELETE /api/v1/users/me/photo`, ML05) se implementaron sin spec propia y se documentaron **retroactivamente** el 15/12 en `specs/019-fotos-perfil-ml05/spec.md`. | `tests/Rutitas.IntegrationTests/BackendHttpInventoryTests.cs`, `specs/` |
| 11 | Número de agentes de IA | **5 subagentes configurados** en el repositorio (`.opencode/agents/`: arquitecto, revisor de calidad, contratos, SDD y seguridad), de solo lectura. Además el equipo reporta asistentes externos (Codex, Claude, OpenCode) que no se pueden verificar desde el repositorio. | `.opencode/agents/`, `opencode.json` |
| 12 | Número de Skills | **5** (analizar arquitectura, crear spec, crear plan, desglosar tareas, validar coherencia SDD). | `.opencode/skills/`, `skills/README.md` |
| 13 | ¿Memoria.md o similar? | **Sí:** `memoria.md` (298 líneas) y `.specify/memory/constitution.md`, además de `AGENTS.md` y `constitution.md`. | Raíz del repositorio |
| 14 | Pruebas unitarias | **Sí:** 276 métodos de prueba en `Rutitas.UnitTests` (más casos parametrizados). **Regresión completa de las cinco suites en CI** (job ".NET 10 - build, análisis, auditoría y cinco suites", con TRX y cobertura) **en verde** en el PR #31. Antes: 951/951 en `b996213` (08/12) y suites focalizadas hoy en local. | TRX en `test-results/`; TRX `POTTE_MARK_2026-12-15_*` |
| 15 | Pruebas de seguridad | **Sí:** 20 métodos en `Rutitas.SecurityTests` (JWT falsificado, claims inválidos, sesión revocada, falla cerrada del almacén de revocación, escalamiento por asignación masiva, rate limit, no fuga de secretos), más casos negativos 401/403/422/429 dentro de integración, la **matriz de seguridad sobre los 42 endpoints** (`EndpointSecurityMatrixTests`, 84 casos: autorización obligatoria salvo 5 anónimos documentados, sin éxito ni 5xx sin credenciales, cabeceras OWASP y HSTS en todos; **93/93** con inventario y endurecimiento, TRX `POTTE_MARK_2026-12-15_14_17_32`), y **7 pruebas nuevas de endurecimiento** (cabeceras, HSTS, health checks) en `175e15f`: **17/17** junto con inventario y `ApiFlowTests` (TRX `POTTE_MARK_2026-12-15_12_22_57`). DAST ZAP: 119 reglas PASS. | `tests/Rutitas.SecurityTests/`, `SecurityHardeningHttpTests.cs` |
| 16 | Pruebas de integración | **Sí:** 343 métodos en `Rutitas.IntegrationTests` (HTTP real con WebApplicationFactory y MongoDB replica set). Hoy en `93bf101`: viajes/reservas/vehículos 32/32, rate limit por cuenta 7/7, M-08 y fotos 27/28 + 1 omitida por diseño. | TRX `POTTE_MARK_2026-12-15_*` |
| 17 | Endpoints sin algún tipo de prueba | Ver sección C. | Sección C |
| 18 | Otras pruebas | Contrato (OpenAPI, 6 métodos .NET + pruebas Python en CI), arquitectura (2), cobertura de código, escaneo de secretos, auditoría de dependencias, E2E manual con APK Android en emulador y teléfono, prueba real de Content Safety (8/20 solicitudes), autenticación FCM real, **SAST Semgrep, SCA/secretos/misconfig con Trivy, SBOM y DAST con OWASP ZAP**. | CI y evidencias locales; Sección E |
| 19 | Instancias en la nube | **1 Container App, mínimo 0 / máximo 1 réplica** (reporte de Infraestructura, 08/12). | `docs/informe-preguntas-profesor-backend.md` §5 |
| 20 | ¿Dónde se aplica caché? | **No hay caché de datos de aplicación.** Hay caché en memoria de tokens de proveedores (Azure/Google CLI y identidad administrada) y respuestas marcadas `Cache-Control: no-store` en datos personales para **evitar** caché. | `Services/LocalCliTokenSource.cs`, controladores |
| 21 | ¿Redis o similar? | **No.** | — |
| 22 | ¿Logout? | **Sí:** `POST /api/v1/auth/logout` con revocación de sesión por versión; el token deja de ser válido. | `AuthController.cs`, `SecurityTests` |
| 23 | MCP usados | **Ninguno** configurado en el repositorio (`opencode.json` no declara servidores MCP). | `opencode.json` |
| 24 | Bases de datos | **MongoDB 8** (NoSQL, documental) en replica set `rs0` para transacciones. | `Program.cs`, `ci.yml` |
| 25 | Optimización de BD | **22 índices** creados por código (incluidos únicos y TTL para expiración), **transacciones** multi-documento, **paginación** con límites, proyecciones y concurrencia optimista con ETag/versión. | Repositorios en `Rutitas.Infrastructure/` y `Services/` |
| 26 | Load Balancer | **No en producción:** el despliegue reportado tiene 1 réplica. La IaC define el ingress administrado de Container Apps con **1–3 réplicas** y escalado por concurrencia (balanceo), sin desplegar. | `infra/main.bicep` |
| 27 | IaC (Terraform u otro) | **Sí, Bicep** (`infra/main.bicep`): Container Apps, identidad administrada, Key Vault (RBAC, purge protection), Log Analytics, Application Insights y alertas. **Definida, no desplegada.** | `infra/main.bicep`, `infra/README.md` |
| 28 | ¿SSL/TLS? | **Sí:** HTTPS en el ingress de Container Apps (reporte de Infraestructura) y `UseHttpsRedirection`; el host académico usa HTTPS obligatorio con certificado de una CA de laboratorio. **HSTS** (`max-age=31536000; includeSubDomains`) en `175e15f`, verificado por prueba y por ZAP. | `Program.cs`, `Services/SecurityHardening.cs` |
| 29 | Arquitectura | **Monolito modular con API REST** (capas Api / Application / Domain / Infrastructure y módulo RouteRecommender). | `Rutitas.Api.slnx` |
| 30 | ¿Imágenes en CDN? | **No.** Las fotos de perfil van a **Azure Blob Storage privado** (sin CDN); en la demo, a un almacén local equivalente. | `AzurePrivatePhotoBlobs.cs`, `LocalPrivatePhotoHandler.cs` |
| 31 | Observabilidad en la nube | **No activa en la nube.** La IaC define Log Analytics, Application Insights, auditoría de Key Vault y una alerta por errores 5xx, sin desplegar. En `175e15f` hay **health checks** `/health/live` y `/health/ready` (ping a MongoDB) listos para las sondas de Container Apps, y logs con filtros de privacidad. | `Services/SecurityHardening.cs` |
| 32 | ¿JWT con Redis o similar? | **No Redis.** JWT firmado + **versión de sesión y revocación en MongoDB** (falla cerrada si el almacén no responde). | `SecurityTests` |
| 33 | Caching / Rate limiting / Middleware / Pagination / Indexing / JSON serializers / Payload compression | **Caching:** no (solo tokens). **Rate limiting:** sí (por IP y por cuenta en Testing). **Middleware:** sí (cabeceras de seguridad, auth, rate limiter, no-store, rama de fotos, privacidad de Maps). **Pagination:** sí. **Indexing:** sí. **JSON serializers:** sí (System.Text.Json con convertidores propios y rechazo de miembros desconocidos). **Payload compression:** no. | `Program.cs`, controladores |
| 34 | Versionamiento | **Sí:** API versionada por URL (`/api/v1/`); código con Git (commits/SHA, ramas, bundles verificados con SHA-256) y SDK fijado en `global.json`. | `global.json` |

## A. Rúbrica usada para el porcentaje DevSecOps (≈ 80 %)

| Área | Inicio del día | Final | Evidencia que lo sostiene |
|---|---:|---:|---|
| Gestión de secretos | 7 | 9 | Gitleaks (historial completo) y Trivy secret en CI; Key Vault y OIDC definidos |
| SAST | 6 | 10 | CodeQL `security-extended` y Semgrep en CI (PR #31, verde); analizadores .NET |
| SCA y SBOM | 8 | 10 | Trivy en CI bloqueando HIGH/CRITICAL, SBOM CycloneDX como artefacto, Dependabot |
| DAST | 0 | 7 | OWASP ZAP 0 FAIL / 119 PASS (local, sin autenticación); `dast.yml` definido, no ejecutado |
| Seguridad de contenedor | 5 | 8 | Build y Trivy image en CI (verde); usuario no root; falta HEALTHCHECK (LOW) |
| Autenticación, autorización y sesión | 8 | 8 | JWT con versión de sesión, revocación, logout; sin MFA |
| Validación de entradas y API | 9 | 9 | Rechazo de campos desconocidos, validadores, moderación, idempotencia |
| Pruebas de seguridad | 7 | 8 | Suite dedicada + 7 pruebas de endurecimiento; suites en CI (verde) |
| IaC y CD seguro | 1 | 4 | Bicep y CD con OIDC definidos; **no desplegados ni ejecutados** |
| Observabilidad, TLS y cabeceras | 3 | 7 | Cabeceras OWASP, HSTS y health checks verificados; monitoreo y alertas solo definidos |
| **Total** | **54** | **80** | |

## B. Controles OWASP

**Implementados:** SAST con analizadores .NET; SCA con auditoría NuGet; gestión de secretos con Gitleaks y variables de entorno; validación estricta de entradas; autenticación JWT con revocación; autorización por propietario y rol admin; rate limiting; idempotencia; moderación de contenido antes de guardar con falla cerrada; HTTPS; pruebas de seguridad automatizadas.

**Implementados el 15/12 con evidencia:** en CI, CodeQL, Semgrep, Trivy (vulnerabilidades, secretos, misconfig e imagen), SBOM CycloneDX y Dependabot; en local, DAST OWASP ZAP; en el código, cabeceras OWASP Secure Headers, HSTS y health checks (`175e15f`). Definidos sin ejecutar: IaC Bicep, CD con OIDC y DAST en pipeline.

**Faltantes:** despliegue de la IaC con monitoreo y alertas activos (OWASP A09); DAST autenticado; MFA; WAF.

## C. Endpoints y tipo de prueba faltante

- **Seguridad:** **ningún endpoint queda sin prueba.** `EndpointSecurityMatrixTests` cubre los 42 endpoints del runtime (84 casos, 93/93 con inventario y endurecimiento).
- **Integración:** todos los endpoints tienen pruebas HTTP. Cobertura mínima (un solo archivo): `maps/search`, `maps/geocode` y `recommendations/routes` (laboratorio).
- **Unitarias:** las pruebas unitarias cubren **servicios, validadores y políticas**, no controladores. Ningún endpoint tiene una prueba unitaria **del controlador**; su lógica se prueba en la capa de servicios y el endpoint completo en integración y seguridad.
- **Spec:** todos los endpoints tienen spec. La de fotos (`/users/me/photo`) es retroactiva (spec 019).

## D. Ruta de ≈ 80 % a ≥ 90 % (pendiente)

| Acción | Sube aprox. | Requiere |
|---|---:|---|
| Desplegar `infra/main.bicep` con `cd.yml` (OIDC, aprobación, `what-if`) | +4 | Autorización y recursos de Azure |
| Application Insights y alertas recibiendo datos reales | +3 | Despliegue |
| `dast.yml` autenticado contra el ambiente de pruebas | +2 | Despliegue y cuenta sintética |
| MFA para administradores y HEALTHCHECK en la imagen | +2 | Desarrollo y pruebas |

Todo lo pendiente depende de **desplegar en Azure**, que hoy no está autorizado (presupuesto de $0).

## E. Evidencia DevSecOps ejecutada el 15/12/2026

| Herramienta | Alcance | Resultado | Archivo |
|---|---|---|---|
| Semgrep (`p/csharp`, `p/secrets`, `p/dockerfile`) | 93bf101, 413 archivos, 71 reglas | **0 hallazgos** | `semgrep.sarif` |
| Trivy fs (vuln, secret, misconfig) | 93bf101 con dependencias compiladas | **0 vulnerabilidades, 0 secretos**, 1 LOW (HEALTHCHECK) | `trivy.txt` |
| Trivy SBOM | 93bf101 | CycloneDX generado | `sbom.cdx.json` |
| OWASP ZAP API scan | `175e15f`, instancia aislada 127.0.0.1:18446, base `rutitas_dast`, contrato recurrente v0.3 (75 URLs) | **0 FAIL, 119 PASS, 1 WARN** | `zap-dast.html`, `zap-dast.json` |
| GitHub Actions, PR #31 (`7151372`) | CI SDD + Gitleaks, .NET 10 y contratos; `devsecops`: CodeQL, Semgrep, Trivy fs + SBOM, imagen + Trivy | **Todos los checks en verde** | https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/31 |
| xUnit matriz de seguridad | `081edf0`, 42 endpoints | **93/93** (84 de la matriz + inventario + endurecimiento) | `POTTE_MARK_2026-12-15_14_17_32_net10.0.trx` |
| xUnit endurecimiento | `175e15f` | **17/17** | `POTTE_MARK_2026-12-15_12_22_57_net10.0.trx` |

**Triage del aviso de ZAP (SQL Injection [40018] en `/published-routes/{id}`):** **falso positivo.** La respuesta fue **401** (la petición no pasó la autenticación y no llegó a ninguna consulta), el proyecto **no usa SQL** (MongoDB con el driver tipado, sin concatenar consultas) y la variación que detecta la regla es del código de error, no de datos.

