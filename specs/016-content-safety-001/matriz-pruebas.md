# CONTENT-SAFETY-001 - Matriz de pruebas

Estado general: PARTIAL_MOCK / NO-GO PRODUCTIVO

| ID | Escenario | Resultado esperado |
|---|---|---|
| CS-V01 | Texto permitido | approved |
| CS-V02 | Texto severidad intermedia | pending_review |
| CS-V03 | Texto severidad alta | rejected |
| CS-V04 | Imagen permitida | approved |
| CS-V05 | Imagen ambigua | pending_review |
| CS-V06 | Imagen severidad alta | rejected |
| CS-V07 | Texto vacio | 400 |
| CS-V08 | Texto supera limite | 400 |
| CS-V09 | Contexto invalido | 400 |
| CS-V10 | Imagen demasiado grande | 413 |
| CS-V11 | Formato no permitido | 415 |
| CS-V12 | Imagen corrupta | 400 |
| CS-V13 | JWT ausente | 401 |
| CS-V14 | JWT invalido | 401 |
| CS-V15 | Recurso de otro usuario | 403 |
| CS-V16 | Rate limit excedido | 429 |
| CS-V17 | Respuesta upstream invalida | 502 sin publicacion |
| CS-V18 | Proveedor indisponible | 503 sin publicacion |
| CS-V19 | Timeout upstream | 504 sin publicacion |
| CS-V20 | Cancelacion de solicitud | Cancelacion propagada |
| CS-V21 | Estado manipulado por cliente | No aprobado |
| CS-V22 | Cambio posterior de contenido | Nueva evaluacion |
| CS-V23 | Publicacion pendiente | Bloqueada |
| CS-V24 | Publicacion rechazada | Bloqueada |
| CS-V25 | Logs y credenciales | Sin exposicion |
| CS-V26 | Proveedor real deshabilitado | Cero llamadas |
| CS-V27 | Severidad desconocida | Sin aprobacion |
| CS-V28 | Categoria ausente | Sin aprobacion |
| CS-V29 | Imagen con URL arbitraria | Rechazada |
| CS-V30 | Revision humana no autorizada | 403 |

Todas las pruebas funcionales requieren una
implementacion posterior autorizada.

Los ejemplos iniciales seran sinteticos.
No utilizar fotografias ni textos de alumnos reales.


## Resultados experimentales - 2026-11-27

PASS_MOCK significa aprobado exclusivamente en pruebas
sinteticas locales. PARTIAL significa evidencia insuficiente
para cerrar el criterio funcional completo.

| ID | Estado experimental |
|---|---|
| CS-V01 | PASS_MOCK |
| CS-V02 | PASS_MOCK |
| CS-V03 | PASS_MOCK |
| CS-V04 | PASS_MOCK |
| CS-V05 | PARTIAL |
| CS-V06 | PARTIAL |
| CS-V07 | PASS_MOCK |
| CS-V08 | PASS_MOCK |
| CS-V09 | PASS_MOCK |
| CS-V10 | PASS_MOCK |
| CS-V11 | PASS_MOCK |
| CS-V12 | PASS_MOCK |
| CS-V13 | PASS_MOCK |
| CS-V14 | PASS_MOCK |
| CS-V15 | PARTIAL |
| CS-V16 | PASS_MOCK |
| CS-V17 | PASS_MOCK |
| CS-V18 | PASS_MOCK |
| CS-V19 | PASS_MOCK |
| CS-V20 | PARTIAL |
| CS-V21 | PASS_MOCK |
| CS-V22 | PARTIAL |
| CS-V23 | PARTIAL |
| CS-V24 | PARTIAL |
| CS-V25 | PARTIAL |
| CS-V26 | PARTIAL |
| CS-V27 | PASS_MOCK |
| CS-V28 | PASS_MOCK |
| CS-V29 | PASS_MOCK |
| CS-V30 | NOT_RUN |

Resumen:

- PASS_MOCK: 20 escenarios.
- PARTIAL: 9 escenarios.
- NOT_RUN: 1 escenario.

Los 30 escenarios de aceptacion no equivalen al numero
de casos automatizados.

La regresion consolidada contiene 170 casos nuevos Mock
y 38 casos unitarios historicos.

Total local: 208/208.
Inventario CI proyectado: 370.
CI completo pendiente.

No se declara aprobada la integracion real con Azure,
publicacion de recursos, revision humana ni retencion.
