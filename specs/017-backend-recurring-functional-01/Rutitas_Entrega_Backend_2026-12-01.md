# Rutitas | Corte actualizado de entrega académica Backend

**Fecha:** 1 de diciembre de 2026
**Responsable:** Mark Alan Moya Galindo — Backend
**Repositorio:** https://github.com/rutitasrutitas-eng/Rutitas_BackEnd
**Línea base main verificada:** `7244b1698dcc6c18c1b260599ef452b21ffd26c7`
**Dictamen global:** Gate SDD-1 NO APROBADO. Entrega de avances verificables, no liberación productiva.

## 1. Inventario de operaciones sin doble conteo

| Alcance | Operaciones | Estado al corte |
|---|---:|---|
| API original | 7 | Integradas en main |
| DELETE-001 | 4 | Integradas en main |
| MAPS Mock | 4 | Integradas en main mediante PR #13; Mock restringido a Testing |
| Content Safety Mock | 2 | Implementadas en rama independiente, simuladas, PR abierto |
| RECURRENT A/B/C y C08 | 14 | Contrato candidato; incrementos aislados, no API HTTP conectada |
| **Total del alcance contabilizado** | **31** | 15 integradas (incluyen 4 Mock) + 2 Mock en PR + 14 candidatas |

Este inventario no representa el total del catálogo de requisitos de Rutitas ni 31 endpoints funcionales. No acredita despliegue ni conectividad Android. Los incrementos A, B, C y C08 no se agregan como operaciones adicionales: pertenecen al conjunto de 14 candidatas.

## 2. Trazabilidad GitHub

| Módulo | PR | SHA de la rama | CI observada | Estado |
|---|---|---|---|---|
| DELETE-001 | [#7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7) | `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b` | [#66 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) | MERGED |
| RECURRENT v0.3 | [#12](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/12) | `41ce2b8965524085b19c4928f99bd761d90bb5b5` | [#77 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46590373613) | MERGED (documental) |
| MAPS Mock | [#13](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/13) | `85d5b5bee39454306793f4dd388cbbc96771526b` | [#82 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46597651362) | MERGED; corrección #19 también integrada |
| Content Safety Mock | [#14](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/14) | `bbce0ed570ee9381edc19dcf196f96d9e1b012e0` | [#93 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46693158077) | Abierto, sin conflictos; dictamen nativo pendiente |
| A — Publicaciones | [#15](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/15) | `5e731c6c36b57151669c640c8cb17e92f930bb5d` | [#83 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46599424131) | Draft |
| B01 — Salidas | [#16](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/16) | `ca4b90bfe7773de4c9fb2dba3ae1dbaf804b2aac` | [#79 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46593583889) | Draft |
| C01 — Reservas | [#17](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/17) | `d98165fa1e594793db83214ea024a3d1a6119073` | [#80 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46594369785) | Draft |
| C08-01 a C08-06 — Idempotencia | [#18](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/18) | `6c2a0792626ccc4c61c399de2f8aae7ca50904be` | [#88 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46604172606) | Draft |

DELETE-001 fue fusionado mediante `071b9484e50fcc227c2f91c346754c711d8c121e`. Los PR #12 y #13 ya están fusionados; #14–#18 permanecen independientes. PR #19 MAPS Privacy: SHA `8ff109592274c6e5ac90de6a133a7927ff3c66a2`, [CI #91 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46687584860), 303/303 .NET locales; dictamen ULISES-001 favorable con alcance delimitado y autorización de DaRa recibidos. MERGED mediante `e1ea487d99df923a6ff01ccb372e1e9c9cc668cd`. PR #20 DELETE SDD: SHA `48bd70dd4711808b96b7f506f3089732668aa4af`, [CI #92 SUCCESS](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46689921787), exclusivamente documental; MERGED mediante `7244b1698dcc6c18c1b260599ef452b21ffd26c7`. CI de main #94 cancelada; [CI #95](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46694379635) SUCCESS, sobre el nuevo main que incluye ambos merges. La CI #94 permanece cancelada. Los enlaces apuntan a evidencias del repositorio oficial y pueden requerir autorización de acceso.

## 3. Evidencias y alcance de validación

| Incremento | Evidencia | Interpretación |
|---|---|---|
| DELETE-001 | 170/170 pruebas .NET reportadas en regresión local | No autoriza eliminación real; 28 escenarios Android pendientes |
| MAPS anterior | CI #75: 330/330 (SHA anterior `60abcaa`) | No atribuir al SHA corregido |
| MAPS correcciones | 17/17 contrato, 36/36 unitarias, 95/95 integración HTTP/transporte; 148/148 local | CI #82 SUCCESS; hallazgo de logging corregido posteriormente por #19 (303/303, CI #91 SUCCESS, dictamen favorable delimitado) |
| Content Safety | CI histórica #76: 381/381; sincronización R1/R2: 482/482 .NET combinadas (304 pruebas previas verificadas + 178 unitarias corregidas) | CI #93 SUCCESS (5/5 trabajos); sin duplicar regresiones. Se preservó el TRX de fallo original. Auditoría nativa pendiente |
| OpenAPI v0.3 | 14 operaciones, 30 esquemas, 31/31 ejemplos sintéticos; validador OpenAPI PASS reportado | No prueba ejecución de endpoints; v0.2 conservado |
| DEC-09 | 36/36 repeticiones, 5 grupos PASS_PRIMITIVE y 7 PARTIAL | Experimentos sintéticos, no aceptación oficial |
| A01–A03 | 54/54 locales | Servicio de publicaciones, MongoDB y HTTP de laboratorio; controlador no registrado en producto, escrituras HTTP bloqueadas |
| B01 | 33/33 locales | Reglas de planificación, sin persistencia ni endpoints conectados |
| C01 | 30/30 locales | Modelos, reglas e interfaz atómica candidata; sin transacciones de producto |
| C08-01–06 | 94/94 locales | Firma, canonicalización, persistencia, transacciones sintéticas, emisión recuperable y admisión verificada; sin emisor HTTP ni autorización real |
| Integration Lab 01 | 6/6 nuevos; 211/211 regresión | Composición de A/B/C/C08 con multi-asiento, condiciones, cancelación, T-10 y rollback |
| Integration Lab 02 | 8/8 nuevos | Guardas de conductor/vehículo, margen, cancelación global, versión y concurrencia. Asignación sintética, eventos registrados no entregados |

Los cuatro módulos A/B/C/C08 suman 211 casos locales (54+33+30+94). Los laboratorios agregan 6+8: **225 casos distintos**. Lab01 ejecutó 156 unitarias, 55 integraciones modulares y 6 nuevas; Lab02 verificó esa evidencia y ejecutó 8 nuevas. No fueron 225 en una sola corrida. DaRa auditó el ZIP interno y aceptó formalmente el dictamen PASS_LAB_ONLY (225 identificadores distintos, cero fallos u omisiones, 14 casos conjuntos). Los laboratorios fueron ejecutados en worktree detached sobre base histórica `ffe93e73381a556ba0ffff48172599fbfd4f51ce`. La rama funcional autorizada publicará las dos fuentes y evidencia sanitizada; su CI deberá confirmarse por separado. No se suman los totales de CI de ramas independientes como pruebas únicas porque contienen regresiones compartidas. Las pruebas de contrato, las repeticiones experimentales y las pruebas de aceptación son categorías distintas.

## 4. Condiciones pendientes y responsables

- MAPS: PR #19 fusionado tras dictamen favorable ULISES-001 y autorización de DaRa. El hallazgo original está atendido en el alcance evaluado. Conservar los límites de la protección ILogger: proxies, OpenTelemetry, DiagnosticSource, agentes, proveedores externos y Debug/Trace no certificados. Mock deshabilitado por defecto y restringido a Testing. CI posterior a integración #95 SUCCESS, SHA 7244b1698dcc6c18c1b260599ef452b21ffd26c7.
- Content Safety: Byron y Ulises deben concluir el dictamen de SkiaSharp, licencias, seguridad de imágenes, recursos, archivos malformados y aislamiento del proveedor. Merge pendiente.
- RECURRENT: DaRa ratificó 14 operaciones candidatas, incluida `POST /api/v1/idempotency/keys`. Ame debe conciliar DTO, pantallas, ViewModels y repositorios, especialmente lecturas; Mark y Byron deben cerrar transiciones, atomicidad y recuperación.
- C08: revisión de firma, custodia, rotación, revocación y retención por Ulises; canonicalización Kotlin/C# por Ame y Mark; persistencia y atomicidad sintéticas validadas; emisor HTTP, autorización vigente real, recuperación de commit ambiguo real y revisión de retención/DELETE pendientes. Admisión 24 h, recuperación 7 días desde resultado terminal, marcadores mínimo 30 días desde el más tardío entre vencimiento de admisión y resultado terminal. Sin purga automática de irresueltas ni reemisión automática ante incertidumbre.
- A/B/C: desarrollo funcional autorizado exclusivamente en Testing sintético. Autoridad real, implementación de las 14 operaciones y dictámenes para escrituras conectadas siguen pendientes.
- DELETE-001: worker deshabilitado por defecto, ejecución destructiva real no autorizada; privacidad, retención, respaldos y pruebas Android pendientes.

## 5. Restricciones de entrega

Escenarios oficiales REC, DELTA y BYRON-001 no ejecutados: NOT_RUN. Gate SDD-1 global NO APROBADO. Mantener intactas reservas #11 y #12; excluir E23, E26 y E27 del MVP conectado. Sin datos reales, consumo real de Azure, migraciones productivas, despliegues productivos, cambios Google Play ni sustitución de AAB firmado. Presupuesto adicional autorizado: $0 MXN.

## 6. Conclusión

Se entrega un corte verificable del Backend y de sus incrementos publicados. Los resultados de GitHub fueron consultados durante la preparación de este documento; los resultados locales se basan en las salidas de terminal aportadas. Este documento es el informe académico para la rama experimental; no acredita aceptación del producto. Último corte: integración de los PR #19 y #20, 01/12/2026. CI #93 SUCCESS. La base incluye ambos merges y conserva el alcance documental de #20. CI #94 cancelada; #95 SUCCESS confirmado en GitHub. Content Safety #14 continúa separado y no se incorpora a la rama funcional. Actualizar tras nuevas CI, revisiones o merges autorizados. No constituye aprobación de producción ni certificación de la integración completa.

## 7. Evidencia local de laboratorios

- Worktree: `Rutitas_BackEnd_INTEGRATION_LAB_20261201-021233-219600`.
- Lab01: `Rutitas_Integration_Lab_01_Evidence_20261201-021233-219600` (Integrated-Unit.trx, Integrated-Previous.trx, Integrated-New.trx, manifest.json).
- Lab02: `Rutitas_Integration_Lab_02_Evidence_20261201-021738-443961` (Integrated-Lab02.trx, manifest.json).
- Los resultados se sustentan en salidas locales aportadas y en el dictamen PASS_LAB_ONLY comunicado por coordinación; los TRX originales permanecen bajo acceso restringido. El empaquetador comprueba sus hashes y contadores antes de construir un ZIP interno.
- ULISES-001 favorable para el SHA de MAPS #19 con alcance delimitado; los dictámenes de Content Safety e idempotencia continúan pendientes. No confundir CI verde con aprobación independiente.

## 8. Autorización de coordinación recibida el 01/12/2026

DaRa autoriza BACKEND-RECURRENT-FUNCTIONAL-01, rama `feature/backend-recurring-functional-01`, commits, push, PR Draft, CI y las 14 operaciones en Testing aislado. No aprueba los merges individuales ni Gate SDD-1. Se mantiene el bloqueo de escrituras conectadas del producto. La rama funcional debe conservar OpenAPI v0.2 y los SHA fuente; el YAML v0.3 se utiliza como contrato candidato, no como liberación definitiva.

Reprogramación: PREPARED, SCHEDULED, CANCELLED, COMPLETED y DISCARDED. PREPARED y DISCARDED no admiten reservas. Preparar y validar sustituta, cancelar original y reservas, verificar resultado y activar sustituta; no transferir reservas ni reactivar original automáticamente. Excluir únicamente la original al validar sustitución y no otras salidas. Priorizar atomicidad; si hay etapas, persistir progreso, deduplicar, reconciliar incertidumbre, preservar historial y recuperación controlada. No añadir una operación 15 sin autorización.

Validaciones pendientes: commits realmente ambiguos, reconciliación de reclamos, revocación concurrente y DELETE-001, reprogramación con fallos parciales, endpoints HTTP y contrato completo, interoperabilidad Kotlin/C#. Los 225 casos previos no constituyen ejecución de estos pendientes.

## 9. Estado operativo informado por ULISES-001

Azure Container App saludable, West US 2, revisión activa del 19/11/2026 con imagen v1. Atlas M0 AWS N. Virginia, backups reportados inactivos según última evidencia. El SHA Git de esa imagen no está acreditado; el digest OCI no equivale al SHA Git. No se confirma la presencia ni ausencia de datos personales reales. Los siete endpoints originales son el inventario del candidato histórico, no una certificación de disponibilidad remota. Eliminación remota NO OPERATIVA; políticas efectivas de conservación, respaldo y eliminación pendientes. No consultar ni publicar datos personales o secretos.

## 10. Ejecución local de las pruebas recurrentes

Requisitos: SDK .NET 10 según global.json, Docker con MongoDB local replica set rs0, Git y Gitleaks. Usar solo contenedor de diagnóstico loopback verificado y bases sintéticas generadas por las pruebas. No utilizar la configuración de producción ni arrancar Program.cs con datos reales. Desde la raíz de la rama funcional, con replica set local ya activo:

```powershell
$env:RUTITAS_DELETE001_TEST_MONGO = "mongodb://127.0.0.1:27018/?directConnection=true&replicaSet=rs0"
dotnet test .\Rutitas.Api\tests\Rutitas.UnitTests\Rutitas.UnitTests.csproj --configuration Release --filter "FullyQualifiedName~RecurringPublicationTests|FullyQualifiedName~PublicationA02BoundaryTests|FullyQualifiedName~RecurringTripB01Tests|FullyQualifiedName~RecurringBookingC01Tests|FullyQualifiedName~RecurringIdempotencyC08Tests|FullyQualifiedName~RecurringCanonicalC0802Tests"
dotnet test .\Rutitas.Api\tests\Rutitas.IntegrationTests\Rutitas.IntegrationTests.csproj --configuration Release --filter "FullyQualifiedName~PublicationA02MongoTests|FullyQualifiedName~PublicationA03HttpTests|FullyQualifiedName~C0803IntentLedgerTests|FullyQualifiedName~C0804AtomicBookingLabTests|FullyQualifiedName~C0805IssuerRecoveryTests|FullyQualifiedName~RecurringIntegratedLabTests|FullyQualifiedName~RecurringIntegratedLab02Tests"
```

La URI es un ejemplo sin secretos, no una configuración de producción. Los hosts HTTP experimentales usan TestServer y claves efímeras. Los 225 casos se ejecutaron previamente en la composición local; la CI del nuevo SHA será una verificación adicional, no otros 225 casos únicos.

Paquete interno de evidencia: `Rutitas_Integration_Evidence_225_20261201-022140-505314.zip`, SHA256 `A7F150F723645FBB114715961F75E58D9524E4595F38D284E16F9C3ED62CFEFB` reportado en terminal. No publicar el ZIP original ni TRX con rutas locales en repositorio público.
