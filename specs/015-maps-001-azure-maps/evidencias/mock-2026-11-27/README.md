# Evidencia local MAPS-001 Mock

Fecha de regresion: 2026-11-27. Rama feature/maps-001-mock.
Base oficial: ffe93e73381a556ba0ffff48172599fbfd4f51ce.
Revision evaluada: working tree anterior al commit, con 18 cambios; SHA del commit candidato pendiente.
Entorno Windows, SDK .NET 10.0.404, runtime 10.0.15, Testing/TestServer. MongoDB 7.0 temporal local, replica set rs0, eliminado al terminar. No Atlas.

- 300/300 casos .NET, 170 historicos + 130 nuevos MAPS (36 unitarios y 94 de integracion/runtime).
- 14/14 contratos MAPS y 16/16 contratos Content Safety documentales en Python.
- Total 330/330, sin fallos ni omisiones. No es una ejecucion conjunta con la rama Content Safety Mock.
- OpenAPI original y variante Mock validados, delta esperado, ejemplo sintetico y rechazo del valor azure-maps en la variante.
- 5 TRX y 5 reportes Cobertura unicos verificados por SHA-256. Habia dos copias identicas de cada XML, no diez reportes independientes.
- Los porcentajes por suite no son una cobertura consolidada. Las clases async generadas tienen cobertura separada.
- CSV recuperados sin reejecutar pruebas ni alterar originales; hashes de CSV registrados por separado.

| Suite | Casos | Lineas | Ramas |
|---|---:|---:|---:|
| Arquitectura | 2 | 0.00% | 0.00% |
| Contratos .NET | 9 | 0.00% | 0.00% |
| Seguridad | 26 | 11.39% | 8.47% |
| Unitarias | 74 | 20.91% | 17.81% |
| Integracion | 189 | 77.76% | 55.05% |

El 0% corresponde al reporte de esas suites, no a pruebas fallidas. En integracion: MockMapsProvider 100%, MapsController 98.52%, MapsValidator 93.87%, MapsOutputValidator 89.47%. No se afirma cobertura total de MAPS ni garantia de seguridad.

TRX, XML y logs completos permanecen localmente; pueden contener rutas personales. Aqui se incluyen CSV portables y hashes, no logs brutos.
No hay adaptador Azure ni llamadas reales realizadas como parte de MAPS Mock; no se realizo captura de red independiente. No se verificaron cuotas, RBAC, licencias ni infraestructura externa.
Revision independiente, Linux CI, Android, conciliacion contractual, publicacion y produccion pendientes. Presupuesto adicional autorizado: 0 MXN. Produccion NO-GO.
