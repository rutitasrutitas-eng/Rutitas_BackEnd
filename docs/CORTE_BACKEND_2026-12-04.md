# Rutitas · Corte técnico final de Backend

**Responsable** Mark Alan Moya Galindo · **Fecha** 4 de diciembre de 2026, Ciudad de México.

**Dictamen** El núcleo HTTP de Unidad II está implementado y probado en Backend. El catálogo conectado funciona en el APK de laboratorio. La aceptación integral, las escrituras recurrentes conectadas y el despliegue del candidato quedan pendientes.

## Repositorio, candidatos y CI

| Referencia | Rama, SHA o digest | Resultado |
|---|---|---|
| Backend consolidado | `main` · `e9967a75bc99a4a3982ffa4072bb0d3997876756` | CI #122 `SUCCESS`, 497/497 .NET en cinco suites. PR #23 integrado. [Commit](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/commit/e9967a75bc99a4a3982ffa4072bb0d3997876756) · [CI #122](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/47165629068) |
| Experimentos recurrentes | `feature/backend-recurring-functional-01` · cabecera que devuelve GitHub `4d0bc85a49cbe571cf0c9569f73e6f27b7c32225` | PR #21 en borrador. Su descripción cita `ce7992ce483e3f0cd7bbedc042877e107057cf63`. CI #106 `SUCCESS` para ese segundo SHA. Aclarar la diferencia antes de adoptar un candidato recurrente. [PR #21](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/21) · [CI #106](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/46984266557) |
| Backend de la prueba Android | INT04.7 · `7244b1698dcc6c18c1b260599ef452b21ffd26c7` · loopback `8085` | 17/17 verificaciones HTTP y verificador de catálogo `PASS`. MongoDB sintético. Matriz Android–Backend V2 (expediente del equipo) |
| Imagen de dos instancias | OCI `sha256:341387f9fdfe61742381a45f343b50a91fe65c98e26af7e05176a904bc92361b`, construida desde `e9967a75` | `PASS_LAB_ONLY` ratificado por DaRa. Trazabilidad OCI (expediente del equipo) · Verificación de capas (expediente del equipo) |
| Android | `feature/android-release-readiness-v2` · `b1b5453e6548d0b7907c1e55e5ef2ae722fa87c0` | PR #17 en borrador. CI #97 y #98 `SUCCESS`. Compilación Kotlin Release, APK `labInt04` y `labInt05` y prueba de bloqueo sin URL aprobadas localmente. [PR #17](https://github.com/rutitasrutitas-eng/Rutitas_App/pull/17) · [CI #97](https://github.com/rutitasrutitas-eng/Rutitas_App/actions/runs/47295604750) · [CI #98](https://github.com/rutitasrutitas-eng/Rutitas_App/actions/runs/47295610349) |

**PR Backend relevantes fusionados** #5 API de siete operaciones, #7 eliminación de cuentas, #12 conciliación documental de recurrencia, #13 Maps Mock, #14 moderación aislada, #19 observabilidad Maps, #20 documentación de eliminación, #22 recomendador Testing y #23 registro sintético Testing. **Abiertos en borrador** #15 publicaciones A, #16 salidas B, #17 reservas C, #18 idempotencia C08 y #21 integración recurrente. [PR Backend](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pulls?q=is%3Apr)

## Matriz de funcionalidades

| Requisito o funcionalidad | Estado | Pruebas | Integración | Evidencia | Pendiente |
|---|---|---|---|---|---|
| Arquitectura y API | FUNCIONAL EN LABORATORIO | 2 pruebas de arquitectura y 9 de contrato | ASP.NET Core 10, MongoDB y aplicación operativa local | CI #122 y especificación de Unidad II | Ratificar decisiones SDD y reconciliar los estados históricos de arquitectura base |
| RF-U2-01 Registro | COMPLETADO Y VALIDADO | IT_01 y SEC_01. INT04.7 devuelve 201 | Backend Testing, con antecedentes Android INT07 | TRX y log INT04.7 | E2E de Release |
| RF-U2-02 Login | COMPLETADO Y VALIDADO | IT_02 y SEC_02. INT04.7 devuelve 200 | JWT en Testing, con antecedentes Android INT07 | TRX y log INT04.7 | E2E de Release |
| RF-U2-03 Logout | COMPLETADO Y VALIDADO | IT_05 y SEC_05. Logout 204 y rechazo del JWT revocado con 401 | Revocación entre dos instancias en laboratorio | TRX y dictamen V2 | E2E de Release |
| RF-U2-04 Perfil propio | COMPLETADO Y VALIDADO | IT_03 y SEC_03. Perfil 200 y control JWT | Backend Testing | TRX y log INT04.7 | E2E de Release |
| RF-U2-05 Editar perfil | COMPLETADO Y VALIDADO | IT_04 y SEC_04. PATCH y lectura posterior en INT04.7 | Backend Testing | TRX y log INT04.7 | Validar la edición en el candidato móvil y casos de teléfono omitido o nulo |
| RF-U2-06 Listar, filtrar y paginar rutas | COMPLETADO Y VALIDADO | IT_06 y SEC_06. Dos páginas distintas por HTTP con `pageSize=1`. Listado y filtro visual en Android | Catálogo conectado `labInt05` | Matriz V2, TRX, verificador Testing | Anterior/Siguiente en Android y conciliación de `RouteRepository.refreshFromServer()` |
| RF-U2-07 Detalle de ruta | COMPLETADO Y VALIDADO | IT_07 y SEC_07. Detalles de LAB-01 y LAB-02 visibles en Android | Catálogo conectado `labInt05` | Matriz V2 y TRX | E2E de Release |
| Viajes, publicaciones y recurrencia | PARCIALMENTE IMPLEMENTADO | Pruebas aisladas e integración experimental | PRs #15, #16 y #21 en borrador | Código y CI #106 del SHA indicado | Aceptación, guardas compartidas, autorización de escrituras e integración móvil |
| Reservas y cancelación | FUNCIONAL EN LABORATORIO | Casos de capacidad, idempotencia y cancelación en TestServer | Controladores experimentales en Testing, cliente conectado `BLOCKED` | [Especificación aislada de reservas](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/blob/ce7992ce483e3f0cd7bbedc042877e107057cf63/specs/017-backend-recurring-functional-01/functional-01-4-bookings.md) | Aceptación integral y resolución de concurrencia y autorización bajo el alcance aprobado |
| Reprogramación | FUNCIONAL EN LABORATORIO | Transiciones aisladas de salida original y sustituta | Flujo experimental del PR #21 | [Especificación de transiciones](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/blob/ce7992ce483e3f0cd7bbedc042877e107057cf63/specs/017-backend-recurring-functional-01/functional-01-3b1-trip-transitions.md) | Validación integral y coordinación con Android |
| MongoDB | FUNCIONAL EN LABORATORIO | Persistencia, sesión revocada y flujo de datos sintéticos | Mongo compartido en laboratorio de dos instancias | CI #122 y log V2 | Atlas o Mongo remoto autenticado y aislado, índices y acceso mínimo en entorno aprobado |
| Eliminación de cuentas | FUNCIONAL EN LABORATORIO | Admisión, estado, cancelación, recuperación y worker en suites locales | Contrato DELETE v0.4 local | PR #7, PR #20 y anexo TRX | Activación y aceptación operativa del worker y política de retención en despliegue |
| Maps Mock | FUNCIONAL EN LABORATORIO | Búsqueda, geocodificación, inversa, indicaciones y casos negativos INT04.7 | Testing con datos sintéticos | PR #13, PR #19 e INT04.7 | Configuración y aceptación del proveedor de producción |
| Moderación y recomendador | FUNCIONAL EN LABORATORIO | Suites de moderación y pruebas Testing del recomendador | Rutas sujetas a configuración de laboratorio | Backend #14 y #22, TRX de moderación | Aceptación integral y configuración autorizada por ambiente |
| OpenAPI y compatibilidad Android | PARCIALMENTE IMPLEMENTADO | Contrato UNIT2 y siete pruebas de alcance HTTP | Retrofit paginado funciona para listado y detalle. Camino heredado pendiente | OpenAPI y matriz V2 | Cierre del contrato con Móvil, firma de aceptación y pruebas del candidato corregido |
| Seguridad y calidad | FUNCIONAL EN LABORATORIO | 26 pruebas de seguridad, análisis CI, Trivy y verificación OCI | JWT y autorización probados en laboratorio | CI #122, Trivy y log V2 | Dictamen del riesgo residual, cobertura exigida por AC-U2-09 y controles del entorno remoto |
| Balanceo y dos instancias | FUNCIONAL EN LABORATORIO | Revocación cruzada, persistencia y continuidad autenticada al detener A | Docker local, OCI verificado, un documento de usuario sintético | Dictamen DaRa `PASS_LAB_ONLY`. SHA-256 del log `81DD4BF848DD6A91D3B421AE38A5A091D504721E4EACB1FF3D67C242A7CD898A` | Confirmación independiente de volúmenes temporales. Dos réplicas Azure `NOT_RUN` |
| Despliegue Azure | BLOQUEADO | Despliegue del candidato y dos réplicas `NOT_RUN` | Último informe de Ulises: revisión configurada con `rutitas-backend:v1`, cero réplicas en ese momento | Reporte de infraestructura. Digest efectivo y estado actual pendientes de reconfirmación | Autorización, costo comprobado, HTTPS, sondas, restricciones IP, Atlas, permisos y rollback |
| AAB firmado y publicación Play | FUERA DEL ALCANCE APROBADO | `NOT_RUN` | Actividades de Release pendientes de autorización | PR Android #17 y coordinación | Aprobación específica y E2E de Release |

## Porcentajes trazables

La unidad de conteo es cada requisito funcional `RF-U2-01` a `RF-U2-07` del alcance Unidad II. Los estados «COMPLETADO Y VALIDADO» de esas filas corresponden a **Backend** en el ambiente probado. La aceptación integral incluye criterios adicionales. [Especificación Unidad II](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/blob/e9967a75bc99a4a3982ffa4072bb0d3997876756/specs/001-unit2-api/spec.md) · [OpenAPI UNIT2](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/blob/e9967a75bc99a4a3982ffa4072bb0d3997876756/specs/001-unit2-api/contracts/openapi.yaml)

| Indicador | Numerador / denominador | Resultado |
|---|---|---|
| Implementación funcional Backend UNIT2 | 7 operaciones implementadas / 7 RF | **100 %** |
| Validación funcional Backend UNIT2 | 7 operaciones con evidencia HTTP de integración y casos de seguridad asociados / 7 RF | **100 %** |
| Integración Android acreditada en esta corrida de catálogo, sobre todo UNIT2 | RF-U2-06 y RF-U2-07 / 7 RF | **28,6 %** en la evidencia del candidato `b1b5453`. Se cuentan únicamente los dos flujos de catálogo con capturas verificadas en esta corrida. |
| Integración E2E Release contra entorno remoto | 0 RF con esa ejecución / 7 RF | **0 % acreditado**, estado `NOT_RUN` |

**Conteo funcional Backend UNIT2:** 7 totales, 7 implementados, 7 validados en laboratorio, 0 parcialmente implementados, 0 pendientes de implementación, 0 bloqueados y 0 fuera de alcance dentro de ese conjunto. La matriz registra otros alcances por separado.

**Porcentaje global Backend y del ecosistema:** pendiente de una lista única y aprobada del Product Backlog con IDs y responsables. Los 12 criterios `AC-U2`, el alcance experimental y las tareas arquitectónicas `BE-AB` no se suman a los siete RF. La cobertura de integración registrada de 74,56 % de líneas y 49,53 % de ramas pertenece a esa suite. El criterio `AC-U2-09` de cobertura ≥80 % en aplicación y dominio requiere una medición específica para acreditarse.

## Pruebas, evidencias y demostración

- **Backend `e9967a75`.** 185 unitarias, 26 seguridad, 275 integración, 9 contrato y 2 arquitectura. Total 497 aprobadas, 0 fallidas y 0 omitidas en los cinco TRX. Anexo TRX (expediente del equipo) · ZIP de evidencia (expediente del equipo)
- **Demostración en emulador.** Con el host Testing activo en `8085`, abrir `labInt05`, navegar a **Consultar rutas Backend**, mostrar LAB-01 y LAB-02, buscar cada código y abrir su detalle. Después mostrar el resultado HTTP de dos páginas con `pageSize=1`. La interfaz de Android mostró una sola página, por lo que Anterior/Siguiente queda pendiente. Matriz y cinco capturas del catálogo (expediente del equipo)
- **Dos instancias.** Presentar el dictamen y el registro de A/B, el usuario único en MongoDB, el logout cruzado y el perfil autenticado después de detener A. El inventario confirmó la ausencia de contenedores y red temporal. Volúmenes pendientes de confirmación independiente. Trazabilidad y evidencia OCI (expediente del equipo)
- **Seguridad de la imagen de laboratorio.** Trivy verificado para el OCI indicado. Cero hallazgos altos o críticos, 26 medios y 5 bajos. El dictamen residual de Ulises sigue pendiente. JSON Trivy (expediente del equipo)

## Pendientes para cerrar coordinación

- Indexar este corte desde README y memoria y conciliar las matrices SDD sin convertir resultados históricos en aceptación formal. GitHub permite verificar las revisiones publicadas. El estado de ramas y cambios sin publicar en equipos Windows queda pendiente de inventario local. El corte documenta resultados y observaciones en los commits indicados.
- Ame confirma el SHA corregido de rutas y su prueba en Testing. Byron entrega su inventario de integración. Ulises confirma runtime Azure, costo y controles. La Landing Page y su evidencia corresponden al informe de DaRa.
- El candidato OCI de laboratorio conserva el dictamen `PASS_LAB_ONLY`. En Azure siguen `AZURE_DEPLOYMENT: NOT_AUTHORIZED_YET` y `AZURE_TWO_REPLICAS: NOT_RUN`. El presupuesto adicional autorizado es de **$0 MXN**.
