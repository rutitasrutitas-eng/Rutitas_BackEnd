# Memoria de trabajo — Rutitas Backend

## Revisión independiente de la entrega de Mark (13/11/2026)

- Se confirmó en GitHub que `feature/sdd-azure-devsecops` apunta a `2cb6e016cf7e012e4b5f07e71ff330e0789694ae`; `main` apunta a `cc3be2ddbdb837fd9aa6c4a2a68d0ced3028ae11`. No había PR abierto para la rama de Mark al iniciar. La corrección se prepara en `fix/mark-api-devsecops-review`, dirigida a la rama de Mark, sin modificarla directamente.
- La solución contiene API real y cinco proyectos de pruebas. Se restauró con SDK 10.0.400 y se compiló en Release con cero advertencias y errores, también en una copia temporal. Windows Control de aplicaciones bloqueó la carga de DLL (`0x800711C7`) tanto desde OneDrive como desde `%LOCALAPPDATA%\Temp`; Architecture produjo TRX con 2 fallos de carga. Se buscará evidencia de CI por SHA; no se atribuyen a CI las 63 pruebas históricas.
- Se detectó acceso a rutas con JWT de usuario inactivo y aceptación silenciosa de `role` en registro; se prepararon correcciones y pruebas negativas. `global.json`, triggers, TRX y cobertura se alinean para revisión. Véanse [informe técnico](docs/VALIDACION_MARK.md) y [compatibilidad Android](docs/COMPATIBILIDAD_ANDROID.md).
- La Constitución, el contrato entre equipos, el stack y decisiones Azure siguen pendientes de aprobación humana. Esta memoria registra implementación y pruebas observadas, no una ratificación.
- El run [43464562923](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43464562923) del SHA `77d3e1e` aprobó 69/69 pruebas en cinco suites, incluidos tres casos Mongo/Testcontainers; build Release sin advertencias, SDD y Gitleaks correctos, NuGet con 0 advisories. Publicó TRX y Cobertura XML. Un cambio posterior de rate limiting/análisis requiere run propio antes de atribuirle estos resultados.

**Estado:** preparación documental para revisión docente. Constitución y AGENTS propuestos, **no ratificados**.

**Origen:** separación del paquete conjunto `Proyecto Rutitas.zip` entregado para esta tarea.

**Alcance:** proyecto Backend únicamente.

## Actividad documental registrada

1. Se utilizó como fuente la Constitución conjunta candidata de Rutitas y se creó una Constitución autónoma para Backend, manteniendo los 13 principios generales y delimitando su ámbito.
2. Se adaptó AGENTS a este proyecto y se separó la memoria factual.
3. Se conservaron los 11 requisitos, plan y 7 tareas futuras de arquitectura base extraídos de `Backend/arquitectura-base/` de la entrega previa; esa ruta histórica no está incluida en este paquete.
4. Se prepararon definiciones **documentales** de cinco subagentes y cinco skills propias.
5. Se crearon fuentes, estados, decisiones, trazabilidad, integración propuesta y matriz de alineación para que este paquete sea autocontenido.
6. Se creó el repositorio Git local y el commit `8286c36` como respaldo verificable anterior a esta reorganización; los cambios documentales posteriores no están confirmados en Git.
7. Se migraron los cinco subagentes y cinco skills a `.opencode/` con permisos de solo lectura; no se invocaron para ejecutar tareas.
8. Se normalizaron estados, trazabilidad requisito-plan-tarea, referencias locales y el registro de decisiones sin aprobar decisiones humanas.

## Corrección de auditoría (2026-11-03)

- Se corrigieron hallazgos documentales AUD-01..AUD-20 sin aprobar decisiones ni ejecutar tareas.
- Se denegó `websearch` en la configuración y en los cinco agentes, además de `webfetch` y `bash`.
- Se añadieron actores genéricos, supuestos y criterios `AC-BE-01..05` a la spec; se reforzó la trazabilidad y se evitó inventar probabilidades de riesgo.
- Se precisaron las dependencias de `BE-AB-07` con `BACKEND-D06` y el acuerdo de integración.
- Antes de editar se creó un respaldo externo; el commit `8286c36` sigue siendo un snapshot anterior.

## Qué NO se realizó

- No se ejecutó ninguna de las siete tareas del proyecto. Todos los estados son ejecución=`no_iniciado`, verificación=`no_ejecutada`, aprobación pendiente.
- No se implementó software, ni se crearon funcionalidades, endpoints o pantallas específicas.
- No se invocaron subagentes, skills ni herramientas para ejecutar tareas; la configuración OpenCode añadida es documental y de solo lectura.
- No se ejecutaron tests, builds, instalaciones o despliegues para este paquete documental.

## Antecedentes, no resultados de esta entrega

Los informes previos reportaron 83 pruebas de una aplicación experimental RU-03 en Fase 4.1; no pertenecen a esta entrega académica. La candidata móvil React/TypeScript/Vite/Capacitor no acredita una elección oficial de stack. Los ejemplos académicos de Kotlin, .NET y AWS no se consideran decisiones adoptadas.

## Decisiones pendientes y próxima actividad

Ratificar la Constitución propia y AGENTS, confirmar autoridad y repositorio canónico, acordar restricciones del proyecto, revisar integraciones propuestas con el otro equipo y obtener retroalimentación docente. Persisten las inconsistencias en [este reporte](docs/inconsistencias-pendientes.md). Después, esperar la autorización del profesor antes de especificar funcionalidades o ejecutar tareas.

Fuentes detalladas: [documentos consultados](docs/fuentes-consultadas.md). Estado de arquitectura: [spec](specs/000-arquitectura-base/spec.md), [plan](specs/000-arquitectura-base/plan.md), [task](specs/000-arquitectura-base/task.md).

## Preparación para publicación GitHub (2026-11-04)

- Se mantiene este proyecto en su raíz local independiente `Rutitas_Backend`.
- Repositorio oficial asignado: `https://github.com/rutitasrutitas-eng/Rutitas_BackEnd`; remoto local `origin` configurado para preparar la publicación.
- Se preparó un `.gitignore` local para archivos privados, temporales, editor, dependencias y artefactos generados; no excluye documentación SDD.
- Se actualizó `README.md` con alcance y estado documental, estructura, referencias locales y restricciones.
- Preparación validada documentalmente; la publicación queda pendiente de commit y confirmación del push. No afirmar publicada hasta verificar HEAD remoto.
- Constitución pendiente de ratificación; 11 requisitos conservados; 7 tareas continúan `no_iniciado` / `no_ejecutada`.
- Los cinco agentes y cinco skills permanecen como definiciones documentales de OpenCode, sin ejecución ni compatibilidad Codex acreditada.
- No se implementó software, no se definieron operaciones/endpoints, no se seleccionó stack y no se ejecutaron tareas.


## Publicación inicial verificada en GitHub (2026-11-04)

- Se confirmó el push normal de la rama main a https://github.com/rutitasrutitas-eng/Rutitas_BackEnd y se verificó que el HEAD remoto coincide con el commit local.
- El repositorio es público; la publicación de la autoría histórica fue autorizada por el usuario.
- Esta constancia registra únicamente la publicación documental. La Constitución sigue pendiente de ratificación, las siete tareas permanecen sin ejecutar y no se realizó implementación ni selección tecnológica.

## Registro exploratorio de tecnologías y API (2026-11-04)

- Por comunicación del usuario, se registra **NoSQL como requisito docente reportado** y **Azure, AWS o Google Cloud** como únicos proveedores de hospedaje considerados permitidos; falta verificar el documento primario.
- El equipo propuso **ASP.NET Core 10/C#**; se documentó **Google Cloud Run + Firestore NoSQL** como candidato principal, Maps para puntos públicos/rutas y Firebase Authentication como alternativa no elegida.
- Se añadieron anexos de [stack](docs/propuestas-futuras/stack-backend-y-cloud.md) y [7 endpoints exploratorios](docs/propuestas-futuras/inventario-7-endpoints.md) con dos escenarios dependiendo de autenticación. No son `spec.md`, contratos ni decisiones ratificadas.
- Constitución y espejo no modificados; 11 requisitos y las 7 tareas de arquitectura base se mantienen. No hubo implementación, despliegue, pruebas ni ejecución. La actualización documental se publicó mediante push normal en main; el HEAD remoto se verificó coincidente con el commit local.

## Publicación de anexos documentales verificada (2026-11-04)

- Se confirmó el push normal de esta actualización documental a la rama main del repositorio propio.
- El HEAD remoto se comprobó coincidente con el commit local; la revisión directa de GitHub confirmó los documentos del paquete.
- No se implementó software ni se ejecutaron tareas; propuestas tecnológicas y el inventario de endpoints y las alternativas tecnológicas permanecen exploratorios.

## Integración CI/CD-001 (2026-11-11)

- Fuente de archivos: `Rutitas_Pipelines_CI_CD_Preparados.zip`; se integró únicamente la carpeta Backend a la rama `feature/ci-cd-001-bootstrap`, creada desde `main` tras volver a comparar `origin/main`.
- Se añadieron workflows de SDD/Gitleaks, detección de solución .NET, compilación condicional y empaquetado manual de revisión; junto con `docs/CI_CD.md` y `specs/001-ci-cd/`.
- Se añadió `docs/trazabilidad-ci-cd.md` para relacionar CI-01..04, CD-01 y SEG-01 con controles, evidencia y límites. El empaquetado manual no se ejecutó.
- El repositorio no contiene solución `.sln/.slnx` ni `.csproj`; por eso no se afirma build/test de backend. La ruta futura requiere `global.json` con SDK acordado; el workflow no selecciona una versión .NET por inferencia.
- La Constitución y su espejo no se modificaron y siguen `PENDIENTE_RATIFICACION`. Se conservaron ARCH-BE-01..11 y las siete tareas de arquitectura base (`no_iniciado` / `no_ejecutada`).
- El escaneo local de patrones de secretos encontró cero coincidencias. El PR #1 está abierto y el run PR 43058283697 pasó validación YAML, SDD y Gitleaks; detección .NET aprobada y build/tests omitidos por falta de proyecto. No se implementó API ni se desplegó infraestructura.

## CI/CD-003 — Auditoría de integración y preparación (2026-11-11)

- Se comprobó en GitHub que los PR #1 y #2 de CI/CD de Rutitas Backend aparecen **fusionados** en sus respectivas ramas destino; esto no prueba que CI/CD-002 se encuentre en `main` (el PR #2 estaba dirigido a la rama CI/CD-001).
- En el árbol revisado de `main` continúan únicamente el SDD y los workflows; **no se halló código de aplicación ni proyectos compilables**. No se generan proyectos ficticios ni se afirman pruebas de producto.
- Los tests .NET se ejecutarán explícitamente cuando se integren proyectos de pruebas reales; sin .sln/.csproj no se acreditan tests.
- La nueva rama de trabajo CI/CD-003 no autoriza automáticamente un merge a `main`, publicación en Google Play ni despliegue a nube. La Constitución permanece `PENDIENTE_RATIFICACION`; se conservan requisitos/tareas de arquitectura base.
- Antes de editar, el worktree estaba limpio. Se respaldaron todas las refs en ../_Rutitas_CI_CD_003_Backups/2026-11-11_ci003/Rutitas_BackEnd.bundle (SHA-256 5BC0283026EFBF362874DCEFF773461B2DE31D9156FE919E540709C31B5F3A53) y se verificó el bundle. Las versiones originales de .github/workflows/ci.yml y memoria.md quedaron fuera del repo en ../_Rutitas_CI_CD_003_Backup_local/Rutitas_Backend/ con SHA-256 5FC8924FFEEDAC31818837DDD5B9A1E8822ABAB806CDE6AB3752086863243F0E y 8832E694EFECAC9CA8577E9208AC904EC0AA21C4BE7E5F6BA0626A7ADBCB8101.
- El workflow conserva restore/build y ahora encuentra todos los proyectos *Tests.csproj/*Test.csproj, ejecuta dotnet test para cada uno y falla si no encuentra ninguno cuando existe solución .NET. En main no se halló solución ni proyecto; este run no pudo ejercitar el bucle de pruebas reales.

### Publicación y verificación remota

- Rama: feature/ci-cd-003-backend-tests; commit de código verificado: ab68e349dccba431d0873f4f95d8b720d83ff158.
- PR #3: https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/3, abierto hacia main y sin fusionar.
- Actions PR run: https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43081375095. Validación YAML, SDD y Gitleaks: success; detección .NET: success; build/tests: skipped por ausencia de solución/proyecto .NET.
- No se afirma que tests de producto hayan pasado. Pendientes: incorporar código y pruebas reales, aprobar SDK/stack, habilitar Dependency Graph y revisar CI con evidencia por SHA. No se cambió main, Constitución, requisitos ni estados de arquitectura base; no hubo despliegue.

## Corrección de conflictos y advertencias del PR #4 (2026-11-13)

- Antes de modificar se comprobó el worktree limpio y se creó la referencia de respaldo `backup/fix-mark-api-devsecops-review-before-merge-2026-11-13` en `84e9564733a03323cefe1f683d5f795521fd5ac0`.
- Se integró la rama `feature/sdd-azure-devsecops` en su HEAD remoto observado `0f05c07d099c8a4bb396719d804ec0698a29254a` a `fix/mark-api-devsecops-review` mediante merge normal. Merge local resultante: `5c2824e`. Conflictos resueltos en workflow CI, `global.json` y los proyectos Architecture/Contract. No se reescribió historia ni se tocó `main` o la rama de Mark.
- Commit de correcciones de código: `c08f998` (`fix: validate backend inputs and dispose test content`). La actualización documental se confirmará por separado antes del push normal.
- `global.json` fija `10.0.400` con `rollForward: disable`, única versión .NET 10 verificada instalada localmente. Los dos proyectos de pruebas conservan `coverlet.collector` una sola vez, con assets privados.
- La revisión del merge detectó que el commit entrante removía checks de estado activo/revocación, rechazo de role en registro y pruebas de seguridad existentes. Se conservaron las protecciones del PR correctivo y sus regresiones automatizadas; esto requiere revisión de Mark.
- Restore Release completado. Build con análisis completo: 0 errores y 186 advertencias de calidad/API. Se añadieron guardas CA1062 en controladores/repositorios y liberación CA2000 de tres `HttpContent`; el inventario por regla, archivo y prioridad está en `docs/ADVERTENCIAS_ANALISIS_CSHARP.md`. Quedan advertencias CA1031 y otras por revisar; CA1308 no se cambió sin prueba de regresión.
- Suites locales: Architecture 2/2, Contract 3/3, Security 23/23 y Unit 29/29; Integration 10/13. Las otras 3 fallaron al iniciar Testcontainers porque Docker no está disponible en esta máquina. Total observado: 67 aprobadas y 3 bloqueadas por infraestructura de 70.
- Gitleaks local 8.30.0 revisó 18 commits y no detectó secretos; NuGet Audit transitive encontró 0 advisories. CodeQL/Trivy no están instalados y Docker no está disponible.
- GitHub Actions [run 43537627859](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43537627859) para `f03bdf2c1ebd50f8d830c9eeaf788e084d87837d` terminó con tres jobs success; Gitleaks y YAML/SDD aprobaron. Las cinco suites: Architecture 2, Contract 3, Integration 13, Security 23 y Unit 29 = 70/70; 0 fallidas/omitidas. Auditoría NuGet: 0 advisories. TRX/Cobertura y JSON de auditoría se conservaron como artefactos.
- El run [43538064486](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43538064486) del commit documental `e6ad72b` también terminó con sus tres jobs success y cinco suites ejecutadas. GitHub reportó el PR abierto, no fusionado y mergeable contra el SHA vigente de Mark `0f05c07`.
- Run final comprobado antes de esta anotación: [43538524666](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43538524666), SHA `9d60ab2c21fc52ea43addc64273b2df21594f3b0`, tres jobs success y 70/70: Architecture 2, Contract 3, Integration 13, Security 23 y Unit 29; 0 fallidas/omitidas. Build normal: 0 warnings/errores; análisis: 186 warnings/0 errores; Gitleaks success; NuGet 0 advisories.
- Se intentó actualizar el cuerpo del PR #4 y publicar un comentario con la evidencia; el conector rechazó ambas escrituras con HTTP 403 `Resource not accessible by integration`. El acceso de lectura funciona, pero el PR no se pudo editar desde esta sesión. No se intentó eludir la restricción; véase `docs/VALIDACION_MARK.md`.
- No se cambió arquitectura base, Constitución ni tareas funcionales; no se usaron credenciales Atlas, no se desplegó a Azure y el PR #4 permanece sin fusionar.

## Compatibilidad de patch SDK y regresión JWT sin subject (2026-11-14)

- Estado inicial limpio en `fix/mark-api-devsecops-review`; HEAD remoto verificado `808bb225c1e494f38dad951aaa08b177104b4fb4`; base de Mark `0f05c07d099c8a4bb396719d804ec0698a29254a`. Se guardó referencia de respaldo `backup/fix-mark-api-devsecops-review-before-sdk-401-2026-11-14`.
- `global.json` conserva `10.0.400` y usa `rollForward: latestPatch`. El único SDK instalado es `10.0.400`, confirmado con `dotnet --version`; no se declara probado `10.0.401`.
- Se añadió regresión en `JwtValidationTests.cs`: firma mediante `TestApiFactory` config real; token con issuer/audience vigentes, expiración futura y `jti`, sin `sub`; control de token válido devuelve 200 y el token sin subject devuelve 401.
- Restore y build Release local completados; build normal 0 warnings/errores, análisis C# 186 warnings/0 errores. Prueba nueva 1/1. Suites locales: Architecture 2, Contract 3, Security 24, Unit 29 pasaron; Integration 10/13, con 3 fallos de inicialización de Testcontainers porque el Docker Engine no está disponible. Total 68 aprobadas y 3 fallidas por infraestructura, de 71.
- NuGet Audit: 0 advisories. Gitleaks 8.30.0 local: 23 commits, sin leaks. Se publicó a la rama existente del PR #4.
- Código publicado en `0bc2736ad320a3c6ac1320693b91504949a8a123`. GitHub Actions [run 43542360312](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43542360312) pasó los tres jobs y 71/71 pruebas (Architecture 2, Contract 3, Integration 13, Security 24, Unit 29), 0 fallidas/omitidas. Gitleaks success, NuGet 0 advisories, build normal 0 warnings/errores y análisis 186 warnings/0 errores.
- `actions/setup-dotnet` en el runner mostró SDK `10.0.404` para channel 10.0.4xx. La máquina local tiene solo `10.0.400`; `10.0.401` exacto no fue ejecutado ni se declara verificado.
- Se reforzó el test para que control válido y JWT sin `sub` se generen con el mismo helper, clave y parámetros de issuer/audience/expiración, difiriendo en el claim `sub`. Commit final de código `2e8495ffde1120f5cc45b941747c5b9e23792532`. Run [43543201150](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43543201150): 3 jobs success y las cinco suites 71/71 (0 fallidas/omitidas); Gitleaks success, NuGet 0 advisories, build normal 0 warnings/errores y análisis 186 warnings/0 errores.
- La documentación quedó en commit `5247fdb472c632b9a762d765ba905002092bd568`; run [43543616458](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/43543616458) pasó también los tres jobs y las cinco suites.
- No se modificó la rama de Mark ni `main`; no se hizo merge, no se usó Atlas productivo ni Azure.


## CONTENT-SAFETY-001 experimental - 2026-11-27

Se registra un incremento experimental independiente
del paquete historico de arquitectura base.

- Autorizacion Mock y ratificacion condicionada SkiaSharp.
- Base oficial ffe93e73381a556ba0ffff48172599fbfd4f51ce.
- PR #11 integrado y cinco jobs posteriores exitosos.
- Regresion local consolidada: 208/208.
- Casos nuevos Mock: 170.
- Inventario proyectado CI: 370.
- Funcionalidad deshabilitada por defecto y Testing only.

Documentacion:
specs/016-content-safety-001/

Evidencias:
specs/016-content-safety-001/evidencias/mock-2026-11-27/

La autorizacion posterior se limita a este incremento.
No ratifica ni modifica la Constitucion, AGENTS o las
decisiones generales de arquitectura base.

Persiste una discrepancia documental de fase que requiere
conciliacion por la autoridad humana competente.

El PR Draft fue autorizado, pero su publicacion aun no
se ha efectuado en el momento de este registro.

Auditoria nativa y CI Linux pendientes.
Merge, Azure real y produccion: NO-GO.
Presupuesto adicional autorizado: 0 MXN.

## Corte técnico Backend · 2026-12-04

Se documentaron las 497 pruebas de Backend en `e9967a75`, la validación de dos instancias en laboratorio y el catálogo Android `labInt05` contra INT04.7. El [corte y su matriz](docs/CORTE_BACKEND_2026-12-04.md) conservan el ambiente y la revisión de cada resultado.

## Implementación de escrituras recurrentes v0.3 (2026-12-08)

- Rama `feature/recurring-writes-product`, creada desde `feature/backend-audit-endpoints` (`8b466256e7cee7400f6c83becab6566df1490cfd`) e independiente de `main`. SHA de esta entrega: `fdab5f08f7a60946700f502f9945850cbc1880a0`.
- Se reutilizó el trabajo previo de publicación mediante cherry-pick de `024e724` y `6cb0f91`, convertido en `4ed97b0` y `57bc426`.
- Se añadieron las escrituras de producto `POST /api/v1/published-routes` y `PATCH /api/v1/published-routes/{publishedRouteId}` con JWT, autoridad de cuenta/titularidad, JSON estricto, idempotencia por recibo, conflicto de versión, transacción con `ReadConcern.Snapshot`/`WriteConcern.WMajority` y mapeo seguro de errores.
- Las 6 lecturas recurrentes ya estaban en la base (`3bd4f13`, incluida en `8b46625`); no se presentan como trabajo nuevo.
- Las 8 operaciones de producto están registradas pero **apagadas por defecto** mediante `Recurring:EnableReads=false` y `Recurring:EnableWrites=false`. Las 6 operaciones restantes siguen solo como laboratorio `[NonController]` en entorno `Testing`.
- Compilación Release: 0 advertencias, 0 errores. Pruebas: Architecture 2/2, Contract 9/9, Integration 433/433, Security 26/26, Unit 357/357; total 827/827, 0 fallidas, 0 omitidas. TRX con SHA-256 en `test-results/`; la integración requirió serializar colecciones por memoria local (configuración solo en `bin/`, sin commit). Replica sets locales `rs0` (27018) y `rs000000000001` (27032), como CI.
- Documentos de cierre: `docs/trazabilidad-recurrentes-v03.md` (matriz de las 14 operaciones) y `docs/informe-preguntas-profesor-backend.md` (respuestas y límites).
- Bloqueos registrados para las 6 operaciones no productizadas: autoridad de vehículo/conductor y elegibilidad; política de ocurrencia/cancelación; autoridad de capacidad/saldo C08 y claves de firma; retención/rotación de idempotencia. Sin ratificación, no se exponen en producto.
- El contrato v0.3 sigue candidato y con Gate SDD-1 **NO APROBADO**; no se declara implementación ratificada, publicada en Azure ni habilitada por defecto.
- Se preservaron sin commit los cambios locales del usuario (`opencode.json`, `UsersController.cs`, `ApiFlowTests.cs`). No hubo push, merge, despliegue, llamadas a proveedores reales ni cambios de infraestructura.
- Siguiente paso: obtener decisión humana sobre las 6 operaciones bloqueadas y autorización del contrato antes de cualquier exposición pública; luego, evidencia de CI por SHA y de Azure/TLS/réplicas/observabilidad/CD a cargo de Ulises.

## Candidato de siete lecturas y reporte de Azure (2026-12-08, ampliacion)

- Uli confirmo que `8b466256e7cee7400f6c83becab6566df1490cfd` esta desplegado en Azure Container Apps; la revision estaba saludable al acreditarse, antes del ultimo cambio de escalado. Configuracion actual: minimo 0, maximo 1 replica. Es un reporte humano; no se verifico desde este repositorio ni se modifico infraestructura.
- Candidato de siete lecturas propuesto: `dff12a4f7e30b7f000a74a01316f97d6a9c95551`, comparado contra `8b46625`. Diff: 12 archivos, 1166 inserciones, 33 eliminaciones. El correctivo atomico no-store es `dff12a4` (2 archivos, 50 inserciones: middleware en `Program.cs` y pruebas en `ApiFlowTests`).
- Composicion: el candidato incluye las escrituras de publicacion de `fdab5f0`, que viajan apagadas por defecto (`Recurring:EnableWrites=false`). Si se requiere un candidato sin codigo de escrituras, aplicar solo `dff12a4` sobre `8b46625`.
- Evidencia focalizada: compilacion Release 0 advertencias/0 errores; `ApiFlowTests` 8/8 (no-store y sesion); `PublishedRoutesRuntimeHttpTests` 3/3 (siete lecturas y banderas); `WritesStayDisabledUnlessTheRuntimeOptsIn` 1/1. Total 12/12, 0 fallidas/omitidas. TRX en `test-results/siete-lecturas-dff12a4/` con SHA-256 registrados en `docs/candidato-siete-lecturas-dff12a4.md`.
- Evidencia HTTP: con JWT, POST/PATCH de publicaciones devuelven 404 con escrituras apagadas; POST a rutas de salidas/reservas devuelve 405; cancelacion devuelve 404; sin JWT, 401. Las mutaciones recurrentes permanecen bloqueadas.
- Los 8/8 acreditan el correctivo focalizado de no-store; no sustituyen la regresion completa. La regresion e integracion completas del candidato siguen pendientes.
- Documentos actualizados: `docs/candidato-siete-lecturas-dff12a4.md` (nuevo), `docs/informe-preguntas-profesor-backend.md` y `docs/trazabilidad-recurrentes-v03.md`.
- Sin push, sin merge, sin despliegue del candidato, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Escritura de viajes con autoridad de vehículo (2026-12-08, nuevo incremento)

- Rama `feature/recurring-writes-vehicles`, creada desde `feature/recurring-writes-product` (`bc6025f`) e independiente de `main`. Commit de código y pruebas: `70038f1` (`feat(recurring): create trips against a server-side vehicle authority`).
- Se productiza una escritura: `POST /api/v1/published-routes/{publishedRouteId}/trips`, guardada por `Recurring:EnableWrites` (404 con la bandera apagada, 401 sin JWT).
- La elegibilidad del vehículo se resuelve en servidor contra la colección `vehicles`: propietario, `status=verified`, asientos 1..4 y capacidad solicitada no mayor a los asientos habilitados. El cliente solo envía `vehicleId`; no puede declarar marca, modelo, color ni asientos.
- Se agregaron `VehicleEligibility` (dominio), `IVehicleEligibilityAuthority` (puerto), `MongoVehicleEligibilityAuthority` (adaptador candidato), `TripCreationJsonInput` (parser estricto), `MongoRecurringTripWriteStore` (transacción, recibos de idempotencia y guardas de conductor/vehículo) y las pruebas `VehicleEligibilityTests` (15) y `TripCreationProductHttpTests` (2).
- Decisiones abiertas respetadas: el registro/revisión de vehículos de `005-conductores-documentos`, la elegibilidad del conductor y la reprogramación siguen pendientes. `mode` distinto de `SCHEDULED` devuelve `409 RESCHEDULE_NOT_ENABLED`; no se inventó transferencia de reservas.
- Evidencia local: compilación Release 0 advertencias/0 errores; Architecture 2/2, Contract 9/9, Unit 372/372, Security 26/26, Integration 439/439; total **848/848**, 0 fallidas, 0 omitidas. TRX en `test-results/recurring-writes-vehicles-70038f1/`; SHA-256 en `docs/candidato-escrituras-vehiculos-70038f1.md`.
- Inventario: runtime normal de 25 a **26** rutas; operaciones recurrentes de producto de 8 a **9/14**; probadas en ruta de producto **9/14**; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**.
- Se actualizaron `docs/trazabilidad-recurrentes-v03.md`, `docs/informe-preguntas-profesor-backend.md` y se creó `docs/candidato-escrituras-vehiculos-70038f1.md`.
- Bloqueos que persisten: las cinco escrituras restantes y la emisión de claves de idempotencia (C08), el registro/revisión de vehículos, la reprogramación, la URL HTTPS de Azure Testing, el bundle `Rutitas_6567172_AzureTesting.bundle` ausente y la validación remota autenticada con Ulises. Gate SDD-1 **NO APROBADO**.
- Sin push, sin merge, sin despliegue, sin Azure, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Registro y selector de vehículos del conductor (2026-12-08, nuevo incremento)

- Rama `feature/recurring-writes-vehicles`. Commit de código y pruebas: `1fb8ac8` (`feat(vehicles): add driver registry, eligible selector and authorized accreditation`).
- Se agregaron seis operaciones al runtime normal: `GET /api/v1/vehicles/me` (`scope=eligible|all`), `POST /api/v1/vehicles`, `PATCH /api/v1/vehicles/{vehicleId}`, `DELETE /api/v1/vehicles/{vehicleId}`, `GET /api/v1/admin/vehicles` y `PATCH /api/v1/admin/vehicles/{vehicleId}/accreditation`.
- El propietario se toma del claim `sub`. El conductor solo declara `make`, `model`, `color` y `declaredPassengerSeats` (1..4); `status` y `enabledPassengerSeats` solo los fija la acreditación administrativa. Un cuerpo con esos campos devuelve `400 INVALID_REQUEST`.
- En Testing, Ulises es el acreditador autorizado con rol `admin`; el registro público nunca crea administradores. La autorización se valida contra el claim `role` y la cuenta persistida.
- `scope=eligible` devuelve solo vehículos propios `verified` con `vehicleId`, `make`, `model`, `color`, `enabledPassengerSeats`; la lista vacía es válida. La revocación es idempotente e inmediata: el selector queda vacío y una nueva programación devuelve `409 VEHICLE_NOT_ELIGIBLE`.
- Banderas nuevas, independientes y por defecto `false`: `Vehicles:EnableReads`, `Vehicles:EnableWrites`, `Vehicles:EnableAccreditation`. Con la bandera apagada la ruta responde `404`; sin JWT, `401`; la superficie administrativa exige rol `admin` (`403` en caso contrario).
- Se agregaron `VehicleRegistryRules`/`VehicleEligibility` (dominio), `VehicleContracts` con parser estricto, `IVehicleRegistry`, el adaptador Mongo de lectura/escritura y las pruebas `VehicleRegistryRulesTests` (36) y `VehicleRegistryProductHttpTests` (2).
- Evidencia local: compilación Release 0 advertencias/0 errores; Architecture 2/2, Contract 9/9, Unit 408/408, Security 26/26, Integration 441/441; total **886/886**, 0 fallidas, 0 omitidas. TRX en `test-results/vehiculos-1fb8ac8/`; SHA-256 en `docs/candidato-vehiculos-1fb8ac8.md`.
- Inventario: runtime normal de 26 a **32** rutas; operaciones recurrentes de producto **9/14**; probadas en ruta de producto **9/14**; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**.
- Documentos: `specs/018-vehiculos-conductor/spec.md`, `specs/018-vehiculos-conductor/openapi-vehiculos-candidate.yaml`, `docs/candidato-vehiculos-1fb8ac8.md` y actualización de `docs/trazabilidad-recurrentes-v03.md`.
- Persisten: flujo documental de `005-conductores-documentos`, elegibilidad del conductor, retención/eliminación de datos del vehículo, las cinco escrituras recurrentes restantes, C08, reprogramación, URL HTTPS de Azure Testing, bundle ausente y validación remota con Ulises. Gate SDD-1 **NO APROBADO**.
- Sin push, sin merge, sin despliegue, sin Azure, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Escrituras recurrentes restantes (2026-12-08, nuevo incremento)

- Rama `feature/recurring-writes-vehicles`. Commit de codigo y pruebas: `de195a6` (`feat(recurring): add edit, cancel, booking and booking-cancel writes`).
- Se productizan las cuatro escrituras restantes del contrato, cada una con bandera propia por defecto `false`: `PATCH /api/v1/trips/{tripInstanceId}` (`Recurring:EnableTripEdit`), `POST /api/v1/trips/{tripInstanceId}/cancel` (`Recurring:EnableTripCancel`), `POST /api/v1/trips/{tripInstanceId}/bookings` (`Recurring:EnableBookingCreate`) y `POST /api/v1/bookings/{bookingId}/cancel` (`Recurring:EnableBookingCancel`).
- Reglas aplicadas: capacidad 1..4 sin exceder asientos habilitados, precio 0..10000 MXN, horizonte de 30 dias, duracion 5..240 min, espera 0..10 min, cierre de reservas 10 minutos antes de la salida; edicion condicionada por `expectedVersion` y sin reservas activas.
- Cancelar viaje cierra la salida, cancela reservas activas y restituye capacidad exactamente una vez en la misma transaccion; cancelar reserva restituye asientos y registra evento. Ambas son idempotentes y conservan historial.
- La reprogramacion sigue fuera de alcance: `ACTIVATE`/`PREPARE`/`DISCARD` y `reasonCode=RESCHEDULE` devuelven `409 RESCHEDULE_NOT_ENABLED`; no se adopto el comportamiento de laboratorio que cancela reservas.
- Evidencia local: compilacion Release 0 advertencias/0 errores; Architecture 2/2, Contract 9/9, Unit 441/441, Security 26/26, Integration 443/443; total **921/921**, 0 fallidas, 0 omitidas. TRX en `test-results/recurrentes-writes-de195a6/`; SHA-256 en `docs/candidato-escrituras-recurrentes-de195a6.md`.
- Inventario: runtime normal de 32 a **36** rutas; operaciones recurrentes de producto **13/14**; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**.
- Sin push, sin merge, sin despliegue, sin Azure, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Emision de credenciales C08 (2026-12-08, nuevo incremento)

- Rama `feature/recurring-writes-vehicles`. Commit de codigo y pruebas: `f3162c3` (`feat(idempotency): issue and enforce server-side idempotency credentials`).
- `POST /api/v1/idempotency/keys` pasa de laboratorio a producto guardado por JWT, rate limit y `Recurring:EnableIdempotencyIssue` (por defecto `false`).
- Credencial opaca determinista `rt1.<hmac-sha256>` derivada con `Recurring:IdempotencyKeySecret` (minimo 32 caracteres, nunca versionado); solo se persiste su digesto. Mismos parametros reproducen la misma credencial y la misma admision; parametros distintos devuelven `409 IDEMPOTENCY_INTENT_CONFLICT`.
- Admision de 24 horas sin renovacion automatica. Un resultado terminal registrado se reproduce sin repetir la mutacion aun pasada la admision; una mutacion nueva devuelve `409 IDEMPOTENCY_ADMISSION_EXPIRED`. La reutilizacion cruzada devuelve `409 IDEMPOTENCY_KEY_REUSED` y se verifica dentro de la transaccion de las siete escrituras.
- Evidencia local: compilacion Release 0 advertencias/0 errores; Architecture 2/2, Contract 9/9, Unit 458/458, Security 26/26, Integration 445/445; total **940/940**, 0 fallidas, 0 omitidas. TRX en `test-results/recurrentes-c08-f3162c3/`; SHA-256 en `docs/candidato-c08-f3162c3.md`.
- Inventario: runtime normal **37** rutas; operaciones recurrentes de producto **14/14**; C08 implementado **1/3** (las dos propuestas de recuperacion/reconciliacion siguen separadas y no ratificadas); habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**.
- Pendientes: firma/rotacion/custodia del secreto, revocacion (sin ruta en el contrato), purga y busqueda durable mas alla de 7 dias, y decision de exigir emision de servidor para toda clave. Hoy las claves no registradas siguen admitiendose para no romper el contrato candidato.
- Se actualizaron `docs/trazabilidad-recurrentes-v03.md` y se crearon `docs/candidato-escrituras-recurrentes-de195a6.md` y `docs/candidato-c08-f3162c3.md`.
- Sin push, sin merge, sin despliegue, sin Azure, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Adaptador Azure Maps integrado (2026-12-08, nuevo incremento)

- Rama `feature/recurring-writes-vehicles`. Commit de codigo y pruebas: `b996213` (`feat(maps): integrate Azure Maps adapter behind configuration`). Se reutilizo `a8780c4` sin cambios de comportamiento.
- `Maps:Provider` selecciona `Mock` (solo Testing) o `AzureMaps`; un valor desconocido falla al iniciar. `Maps:Enabled` sigue en `false` por defecto. Azure exige `Maps:Azure:AccountId` y toma el token de `Maps:Azure:AccessToken` o `AZURE_MAPS_ACCESS_TOKEN`; no se versiona ningun secreto.
- La busqueda ya no devuelve `provider: "mock"` fijo: devuelve el proveedor configurado (`mock` o `azure-maps`) y el OpenAPI candidato declara ese campo con enum.
- `MapsOutputValidator` conserva las reglas estrictas del mock y valida respuestas Azure: textos acotados, pais, coordenadas, ruta `LineString` de 2 a 100000 puntos con origen y destino exactos y proveedor esperado; una respuesta incoherente devuelve `502`.
- Pruebas nuevas: `AzureMapsProviderTests` (5) y `MapsAzureHttpTests` (4) con upstream controlado; las 104 pruebas de Maps quedan verdes. No se llamo a `atlas.microsoft.com` ni se crearon recursos o secretos.
- Evidencia local: Architecture 2/2, Contract 9/9, Unit 463/463, Security 26/26, Integration 451/451; total **951/951**, 0 fallidas, 0 omitidas. TRX en `test-results/maps-azure-b996213/`; SHA-256 y detalle en `docs/candidato-azure-maps-b996213.md`.
- Inventario: runtime normal **37** rutas (Maps ya existia); operaciones recurrentes **14/14**; C08 **1/3**; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure con estas rutas **0**; llamadas reales a Azure Maps **0**.
- Pendientes: AccountId/token Entra autorizado, RBAC y cuota, versiones upstream definitivas, licenciamiento/atribucion/cache, proveedor cartografico Android y ratificacion del contrato MAPS-001.
- Sin push, sin merge, sin despliegue, sin Azure real, sin proveedores reales y sin cambios de infraestructura. Se preservo `opencode.json` sin commit.

## Estado de proveedores restantes (2026-12-08, reporte)

- Documento: `docs/estado-proveedores-restantes-b996213.md`, referido al codigo probado `b996213` y al cierre documental `ec7b1db`.
- **Azure Maps:** adaptador implementado y probado con upstream controlado; proveedor real **no acreditado** (0 llamadas).
- **Content Safety:** dos rutas (`/moderation/text`, `/moderation/image`) con `MockContentSafetyProvider`, apagadas por defecto y restringidas a Testing; proveedor real **no implementado ni acreditado**, contrato candidato y auditoria nativa pendiente.
- **Recomendaciones:** `POST /api/v1/recommendations/routes` sigue siendo laboratorio aislado con fixture sintetico `ML04_PUBLIC_FIXTURE_V1`; **no** usa fuente definitiva, no tiene contrato de producto y carece de pruebas unitarias del motor.
- **PUSH/FCM:** no hay contrato, proveedor, credenciales ni codigo. Se documentaron cinco propuestas no implementadas (registro/revocacion de dispositivo, bandeja, marcado de lectura y preferencias) y cinco eventos candidatos.
- Bloqueos exactos: autorizacion/credencial Azure Content Safety y dictamen nativo; decision de fuente definitiva y contrato de recomendaciones; decision de proveedor PUSH/FCM, consentimiento y retencion.
- Sin push, merge, despliegue, recursos Azure, secretos nuevos ni cambios de infraestructura. `opencode.json` se preservo sin commit.

## Cierre documental del incremento (2026-12-08)

- Commits documentales: `ec7b1db` (Azure Maps), `0183b49` (proveedores restantes) y `c812acf` (matriz consolidada de 14 operaciones, C08 y dos recuperaciones). Codigo probado: `b996213`.
- `docs/trazabilidad-recurrentes-v03.md` seccion 13 deja la matriz vigente con bandera, implementacion, prueba y SHA por operacion; las dos propuestas de recuperacion/reconciliacion C08 quedan fuera de las 14 y sin ratificar.
- Estado global sin cambios: runtime normal **37** rutas; 14/14 operaciones recurrentes en producto guardado y probadas; C08 **1/3**; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure con estas rutas **0**; proveedores reales acreditados **0**; llamadas reales a Azure Maps **0**.
- Evidencia de las cinco suites en `test-results/maps-azure-b996213/`: Architecture 2, Contract 9, Unit 463, Security 26, Integration 451; total **951/951**, 0 fallidas, 0 omitidas. `test-results/` y `deliverables/` siguen sin versionar.
- Gate SDD-1 **NO APROBADO**. `opencode.json` se preservo sin commit.

## C08 recuperación R1/R2 (2026-12-09)

- Rama `feature/c08-recovery-impl`. Commit de código y pruebas: `e01c92f` (`feat(idempotency): add C08 credential recovery and durable result query`).
- Se añadieron dos lecturas de solo lectura con banderas independientes por defecto `false`: `GET /api/v1/idempotency/keys/{intentId}` (R1) y `GET /api/v1/idempotency/operations/{intentId}` (R2), con rate limit `idempotency-recovery` (30/min por `sub`).
- R1 reproduce la credencial desde los parámetros persistidos y verifica el digesto; R2 lee el recibo terminal existente. Ninguna reemite, repite la mutación, altera capacidad ni extiende la admisión. Duplicados, digesto alterado, recibo ausente o mayor a 7 días fallan cerrados.
- Se corrigió un defecto de laboratorio: los nombres de base de datos de prueba excedían 63 caracteres; no afectó código de producto.
- Evidencia local en `test-results/c08-recovery-e01c92f/`: Architecture 2/2, Contract 9/9, Unit 478/478, Security 26/26, Integration 454/454; total **969/969**, 0 fallidas, 0 omitidas. SHA-256 en `docs/candidato-c08-recuperacion-e01c92f.md`.
- Conteos: runtime normal **39** rutas; 14/14 recurrentes; C08 **3/3** candidatas; habilitadas por defecto **0**; ratificadas **0**; desplegadas en Azure **0**.
- Gate SDD-1 **NO APROBADO**. Pendientes: nombres de DTO/estado, índice único `(account, environment, intentId)`, retención/purga y rotación/custodia del secreto.
- Sin push, merge, despliegue, Azure, proveedores reales ni cambios de infraestructura. `opencode.json` se preservó sin commit.

## Corrección de Gitleaks del PR #21 (2026-12-09)

- El escaneo de historial `gitleaks git --redact=100 --exit-code 1` detectó 2 hallazgos `generic-api-key`, ambos la misma constante `Secret` sintética en las pruebas HTTP de idempotencia (`f3162c3`, `e01c92f`). La otra constante, `SyntheticPassword`, no fue marcada.
- Se verificó que ambas son fixtures de pruebas en memoria: `Secret` se inyecta solo como configuración local de `TestApiFactory` y `SyntheticPassword` solo registra usuarios aleatorios `@example.test`; MongoDB es local (`127.0.0.1:27018/27032`). No hay copia en producción, configuración ni `main`; el secreto real de `Recurring:IdempotencyKeySecret` sigue sin versionarse.
- Se añadieron dos excepciones puntuales por huella exacta en `.gitleaksignore`; la regla `generic-api-key` sigue activa y no se añadieron exclusiones globales. Escaneo posterior: 0 hallazgos en 115 commits.
- Sin reescritura de historial, push, merge a `main` ni despliegue. `opencode.json`, `deliverables/` y `test-results/` quedaron fuera del commit.

## M-05 — decisión de reprogramación opción B (2026-12-12)

DaRa ratificó por escrito el flujo escalonado para implementación experimental local: crear reemplazo `PREPARED` vinculado al mismo conductor/publicación, oculto y no reservable; cancelar original y reservas activas atómicamente con `RESCHEDULE`, preservando snapshots e historial; activar después de confirmar cancelación y revalidar disponibilidad, capacidad, vehículo, conductor y conflictos; sin transferencia de reservas, que serán voluntarias; ante fallo de `ACTIVATE`, conservar `PREPARED` y permitir recuperación idempotente; nunca reactivar el original; `DISCARD` no revierte la cancelación. Mantener autorización, concurrencia, atomicidad, privacidad e idempotencia C08.

Se implementó el candidato local en `codex/backend-m05-reschedule`, base `9692e300aeeeff0afcc07efaa464e9622a3d9fa2`. El YAML mantiene separados 14 operationId del candidato recurrente v0.3 y dos propuestas de recuperación C08 (16 en total). `Recurring:EnableTripReschedule` queda `false` si no se configura y gobierna solo el ciclo M-05, sin bloquear CREATE SCHEDULED, EDIT ni cancelaciones ordinarias, que conservan sus guardas propias; no se habilitó ningún ambiente conectado. Validación local 12/12/2026: unitarias 505/505; HTTP focales TripCreation 6/6 y RecurringWrites 2/2 en MongoDB 7 de loopback efímero con replica set; XML bajo `Rutitas.Api/tests/*/TestResults/`. Incluye reintento/replay, fallo transaccional inducido con fixture sintético, conflicto de agenda, bandera default-off, concurrencia y ausencia de transferencia. Sin operaciones externas, push, merge, despliegue ni modificación U-06.

Esta aceptación solo cubre M-05 opción B. No cierra `BACKEND-D06`, no ratifica las restantes DEC, Gate SDD-1 ni Release; caducidad de PREPARED, reclamaciones de recursos, retención/purga y política de misma ocurrencia siguen sin decidir.
