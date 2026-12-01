# MAPS-001 Mock - Autorizacion experimental

Fecha: 2026-11-27.
Autoridad: DaRa, coordinacion de Rutitas.

Decision del desarrollo local: aprobado.
Ejecucion: en_curso.
Verificacion: no_ejecutada.
Tipo: simulada.

Rama: feature/maps-001-mock.

Base oficial:
ffe93e73381a556ba0ffff48172599fbfd4f51ce

## Alcance

- GET /api/v1/maps/search
- GET /api/v1/maps/geocode
- GET /api/v1/maps/reverse-geocode
- POST /api/v1/maps/directions

Autorizados: desarrollo, pruebas y commits locales.

No autorizados: push, PR, merge, despliegue,
consumo real de Azure o modificaciones de Atlas.

Android y AAB permanecen intactos.

## Conciliacion documental

AGENTS y Constitution conservan restricciones
historicas de una fase academica documental.

La autorizacion posterior habilita exclusivamente
el incremento experimental MAPS-001 Mock.

No implica ratificacion de Constitution,
modificacion normativa ni autorizacion productiva.

## Contrato experimental

El contrato original requiere provider azure-maps.

Para evitar atribuir resultados simulados a Azure
se propone una variante independiente con
provider igual a mock.

El contrato original permanece intacto.

Decision de variante contractual: propuesto.
Conciliacion con DaRa y Android: pendiente.

No agregar campos al esquema DirectionsResponse.

## Datos y comportamiento Mock

- Tres lugares ficticios identificados como MOCK.
- Sin datos personales.
- Sin consultas externas.
- Sin persistencia ni cache de resultados.
- Pais MX como conjunto de fixtures.
- Otros codigos de pais validos: sin resultados.
- Geocode por coincidencia exacta sin distinguir caso.
- Reverse geocode por proximidad de hasta 1000 metros.
- Geometria LineString en orden longitud, latitud.
- Distancia esferica multiplicada por 1.20.
- Velocidad simulada driving: 40 km/h.
- Velocidad simulada walking: 4.5 km/h.
- Recorrido estacionario: sin resultado.
- departAt no modifica el resultado sintetico.
- calculatedAtUtc representa el instante de calculo.

Estas reglas son decisiones tecnicas del Mock,
no reglas confirmadas de Azure ni navegacion real.

## Trazabilidad inicial

T13: modelos y validadores Application.
T14: interfaz IMapsProvider.
T15: MockMapsProvider.
RF-01 a RF-04: operaciones del proveedor simulado.
RF-05: modelos independientes del proveedor.

Pendientes: DTO HTTP, controladores, autenticacion,
autorizacion, runtime Testing-only, rate limiting,
timeout, normalizacion de errores, pruebas y CI.

Presupuesto adicional autorizado: 0 MXN.
Produccion: NO-GO.


## Resultado local Mock (2026-11-27)

Consultar [matriz de verificacion local](evidencias/mock-2026-11-27/matriz-pruebas-mock-local.md) y [evidencia de regresion](evidencias/mock-2026-11-27/README.md). Esta actualizacion no ratifica el contrato, las tareas de Azure ni los gates oficiales. Conciliacion DaRa/Ame y publicacion pendientes.
