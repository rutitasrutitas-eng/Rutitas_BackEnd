# CONTENT-SAFETY-001 - Evidencia experimental Mock

## 1. Identificacion

- Fecha: 2026-11-27.
- Rama: feature/content-safety-001-mock.
- SHA base: 38bc08538eb61ae99824804d960ee2aaa9b97cfe.
- Entorno: Testing.
- Plataforma validada: Windows.
- Framework: .NET 10.
- Estado: candidato experimental local.
- Produccion: NO-GO.

La evidencia corresponde al arbol de trabajo local,
no a un commit publicado ni a una certificacion de seguridad.

## 2. Alcance implementado

- POST /api/v1/moderation/text.
- POST /api/v1/moderation/image.
- Proveedor exclusivamente simulado.
- Politica centralizada mock-candidate-v1.
- Feature flag deshabilitado por defecto.
- Activacion restringida a Testing.
- Autenticacion JWT y validacion de sesion.
- Limites de solicitudes por usuario.
- Validacion de texto por puntos de codigo Unicode.
- Rechazo de propiedades JSON desconocidas y duplicadas.
- Decodificacion y recodificacion JPEG y PNG.
- Limites de archivo y dimensiones.
- Control del cuerpo HTTP mediante middleware.
- Limites de concurrencia por proceso.
- Respuestas controladas ante fallos del proveedor.
- Vinculacion de decisiones a propietario y contenido.
- Consumo unico de decisiones favorables.
- Aprobacion exclusiva de fixtures sinteticos.

## 3. Limites candidatos

| Control | Valor |
|---|---|
| Texto | 2000 puntos de codigo Unicode |
| Cuerpo HTTP textual | 32 KiB |
| Archivo de imagen | 4 MiB |
| Cuerpo multipart | 4 MiB + 64 KiB |
| Dimensiones | 4096 x 4096 |
| Presupuesto de evaluacion | 8 segundos |
| Rate limit texto | 10 por minuto |
| Rate limit imagen | 5 por minuto |
| Solicitudes simultaneas | 4 por proceso |
| Decodificaciones simultaneas | 2 por proceso |
| Vigencia experimental de decision | 2 minutos |

El presupuesto temporal es cooperativo y no garantiza
la interrupcion inmediata de operaciones nativas.

## 4. Regresion consolidada

| Suite | Total | PASS | FAIL | Omitidas |
|---|---:|---:|---:|---:|
| Unitarias Mock | 86 | 86 | 0 | 0 |
| Integracion HTTP Mock | 72 | 72 | 0 | 0 |
| Total | 158 | 158 | 0 | 0 |

Evidencias TRX SHA-256:

- content-safety-unit.trx: A322C36A362FD0A9CED513C9426C201FBA2623D882A7135CB36B8423AFA40FC0
- content-safety-http.trx: 013C517087E4DB9CF378EB94335D6E9EA6B5DE1913D09D27E8137E1D92B8FDA1

Las evidencias originales se conservan fuera del repositorio.

## 5. Conciliacion funcional experimental

PASS_MOCK: comportamiento comprobado dentro del alcance sintetico.
PARTIAL: evidencia limitada o integracion real pendiente.
NOT_RUN: escenario funcional no ejecutado.

| ID | Escenario | Estado | Evidencia o limitacion |
|---|---|---|---|
| CS-V01 | Texto permitido | PASS_MOCK | Fixture aprobado |
| CS-V02 | Texto intermedio | PASS_MOCK | Decision pendiente |
| CS-V03 | Texto severidad alta | PASS_MOCK | Decision rechazada |
| CS-V04 | Imagen permitida | PASS_MOCK | PNG sintetico exacto |
| CS-V05 | Imagen ambigua | PARTIAL | Clasificacion simulada |
| CS-V06 | Imagen severidad alta | PARTIAL | Falta caso HTTP determinista de rechazo |
| CS-V07 | Texto vacio | PASS_MOCK | HTTP 400 |
| CS-V08 | Texto excesivo | PASS_MOCK | HTTP 400 y limites Unicode |
| CS-V09 | Contexto invalido | PASS_MOCK | HTTP 400 |
| CS-V10 | Imagen excesiva | PASS_MOCK | HTTP 413 |
| CS-V11 | Formato incorrecto | PASS_MOCK | HTTP 415 |
| CS-V12 | Imagen corrupta | PASS_MOCK | HTTP 400 para casos probados |
| CS-V13 | JWT ausente | PASS_MOCK | HTTP 401 |
| CS-V14 | JWT invalido | PARTIAL | Verificado para texto |
| CS-V15 | Recurso ajeno | PARTIAL | Vinculacion interna, sin publicacion real |
| CS-V16 | Rate limit | PASS_MOCK | HTTP 429 y aislamiento |
| CS-V17 | Upstream invalido | PASS_MOCK | HTTP 502 sintetico |
| CS-V18 | Proveedor indisponible | PASS_MOCK | HTTP 503 sintetico |
| CS-V19 | Timeout | PASS_MOCK | HTTP 504 sintetico |
| CS-V20 | Cancelacion | PARTIAL | Propagacion interna probada |
| CS-V21 | Estado manipulado | PASS_MOCK | Rechazo de campos no autorizados |
| CS-V22 | Cambio de contenido | PARTIAL | Vinculacion y consumo interno |
| CS-V23 | Publicacion pendiente | PARTIAL | Sin decision favorable consumible |
| CS-V24 | Publicacion rechazada | PARTIAL | Sin decision favorable consumible |
| CS-V25 | Logs y credenciales | PARTIAL | Respuestas probadas, auditoria integral pendiente |
| CS-V26 | Proveedor real deshabilitado | PARTIAL | Mock exclusivo, sin auditoria de trafico |
| CS-V27 | Severidad desconocida | PASS_MOCK | Politica rechaza resultado invalido |
| CS-V28 | Categoria ausente | PASS_MOCK | Politica rechaza resultado incompleto |
| CS-V29 | URL arbitraria | PASS_MOCK | Solicitudes rechazadas |
| CS-V30 | Revision humana no autorizada | NOT_RUN | Funcionalidad fuera del alcance actual |

Resumen:

- PASS_MOCK: 20.
- PARTIAL: 9.
- NOT_RUN: 1.

La matriz contractual original permanece intacta.

## 6. Conciliacion de tareas

- CS-T11: autorizacion limitada al desarrollo experimental.
- CS-T12: proveedor Mock implementado y probado localmente.
- CS-T13: politica candidata implementada y probada localmente.
- CS-T14: controles internos parciales; publicacion real pendiente.
- CS-T15: 158 pruebas Mock aprobadas; matriz funcional real incompleta.
- CS-T16 a CS-T24: permanecen sujetas a revision y autorizacion.

No se modifica el estado historico de tasks.md.

## 7. Dependencias candidatas

- SkiaSharp 4.158.0.
- SkiaSharp.NativeAssets.Linux.NoDependencies 4.158.0.

La incorporacion experimental fue realizada antes de contar
con la ratificacion explicita de la dependencia.

La publicacion del cambio queda bloqueada hasta obtener
la decision formal correspondiente.

La auditoria NuGet no sustituye la evaluacion de riesgos
de componentes nativos ni las pruebas en Linux.

## 8. Limitaciones pendientes

- Ratificacion formal del decodificador.
- CI Linux y regresion completa del Backend.
- Pruebas de transporte real en Kestrel.
- Concurrencia sostenida y conexiones lentas.
- Consumo total de memoria administrada y nativa.
- Revision de imagenes animadas y estructuras corruptas.
- Orientacion EXIF y comportamiento de metadatos.
- Uniformidad de ProblemDetails para autenticacion.
- Validacion de registros y ausencia de datos sensibles.
- Conciliacion del contrato con Android.
- Revision independiente de seguridad.
- Politica definitiva de moderacion y privacidad.
- Retencion de decisiones y datos.
- Integracion de controles de publicacion reales.

## 9. Inventario historico

- Backend y DELETE-001: 170 pruebas CI.
- Contratos MAPS: 14 pruebas CI.
- Contratos Content Safety: 16 pruebas CI.
- Content Safety Mock: 158 pruebas locales.

Inventario acumulado: 358 casos.

No representa una ejecucion conjunta sobre un mismo commit.

## 10. Decision de salida

- Regresion experimental local: PASS.
- Cierre contractual completo: PARTIAL.
- Publicacion de rama: pendiente de autorizacion.
- Merge: NO-GO.
- Produccion: NO-GO.
- Consumo real de Azure: no autorizado.
- Datos personales reales: prohibidos en esta etapa.
- Presupuesto adicional autorizado: 0 MXN.
