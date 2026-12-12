# MAPS-001 - Matriz de trazabilidad

Estado: CANDIDATE

| Requisito | Operacion | Pruebas propuestas |
|---|---|---|
| RF-01 | GET /maps/search | MAP-V01, V02, V03 |
| RF-02 | GET /maps/geocode | MAP-V04, V05 |
| RF-03 | GET /maps/reverse-geocode | MAP-V06, V07 |
| RF-04 | POST /maps/directions | MAP-V08, V09, V10 |
| RF-05 | DTO normalizados | MAP-V11 |
| RF-06 | ProblemDetails | MAP-V12 a V17 |
| RNF-01 | JWT y autorizacion | MAP-V12, V13 |
| RNF-02 | Identidad administrada | MAP-V18 |
| RNF-03 | Proteccion de secretos | MAP-V19 |
| RNF-04 | Timeout y cancelacion | MAP-V16, V17 |
| RNF-05 | Rate limiting | MAP-V14 |
| RNF-06 | Privacidad de logs | MAP-V20 |
| RNF-07 | Reintentos controlados | MAP-V21 |
| RNF-08 | Restricciones de cache | MAP-V22 |
| RNF-09 | Presupuesto | MAP-V23 |

## Gates propuestos

- G0: alcance y autorizacion documental recibidos.
- G1: especificacion y contrato candidatos.
- G2: arquitectura y seguridad propuestas.
- G3: implementacion simulada pendiente.
- G4: pruebas y conciliacion Android pendientes.
- G5: revision independiente y cierre pendientes.

Esta numeracion es propuesta y debe conciliarse
con la metodologia oficial de Rutitas.

No equivale a la aprobacion formal de los gates.


## Resultado local Mock (2026-11-27)

Consultar [matriz de verificacion local](evidencias/mock-2026-11-27/matriz-pruebas-mock-local.md) y [evidencia de regresion](evidencias/mock-2026-11-27/README.md). Esta actualizacion no ratifica el contrato, las tareas de Azure ni los gates oficiales. Conciliacion DaRa/Ame y publicacion pendientes.

## Resultado local con adaptador Azure controlado (2026-12-08)

Commit `b996213`, origen `a8780c4`. Las cuatro operaciones (`GET /maps/search`, `GET /maps/geocode`, `GET /maps/reverse-geocode`, `POST /maps/directions`) se ejercitaron contra un upstream simulado; no hubo llamada real a Azure Maps. Evidencia: `docs/candidato-azure-maps-b996213.md` y `test-results/maps-azure-b996213/`.

- RF-01 a RF-04: cubiertos localmente con upstream controlado; RNF-01, RNF-04 a RNF-06 y RNF-08 conservan sus pruebas mock y se amplian al adaptador.
- RNF-02 (identidad administrada) y RNF-09 (presupuesto) siguen sin verificacion real.
- G3 avanza a implementacion local con pruebas; **no** se aprueba G4 ni G5. El contrato y los gates siguen sin ratificar.
