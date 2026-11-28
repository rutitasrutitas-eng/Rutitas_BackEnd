# MAPS-001 Mock - Controles HTTP experimentales

Decision del desarrollo local: aprobado.
Ejecucion: en_curso.
Verificacion funcional: no_ejecutada.
Tipo: simulada.

## Configuracion

Maps:Enabled = false por defecto.
Maps:Provider = Mock por defecto.

Habilitacion exclusiva en Testing.

Activar fuera de Testing o seleccionar otro
proveedor mientras Maps esta habilitado
provoca un fallo de inicio antes de inicializar DB.

## Limites configurables

- Maps:LookupPerMinute = 10.
- Maps:DirectionsPerMinute = 5.
- Maps:GlobalPerMinute = 100.
- Maps:TimeoutMilliseconds = 8000.

El limite global corresponde a MAPS en cada instancia.
Las tres consultas GET comparten limite por usuario.
Directions tiene un limite separado.

Sin colas ni reintentos automaticos.

Los valores de 10 y 5 por minuto y timeout
de ocho segundos proceden de seguridad.md.

El limite global de 100 y el cuerpo JSON de
16 KiB son decisiones experimentales pendientes
de revision por coordinacion.

El limite del cuerpo se aplica durante su lectura.
Las entradas invalidas producen 400 conforme
al contrato candidato.

## Seguridad y privacidad

- JWT existente y sujeto autenticado obligatorio.
- No se introduce una nueva politica de roles.
- Coordenadas obligatorias completas cuando apliquen.
- Campos JSON desconocidos y duplicados rechazados.
- Coordenadas GeoJSON en orden longitud, latitud.
- Respuestas del proveedor verificadas.
- Provider mock obligatorio en Directions.
- Place identificado como MOCK.
- Cache-Control no-store en rutas MAPS.
- Sin persistencia de resultados.
- Sin SDK Azure ni HttpClient externo.
- ProblemDetails sin excepciones internas.
- Timeout y cancelacion del proveedor.

## Limitaciones pendientes

- Pruebas HTTP y unitarias.
- Verificacion de logs del host.
- Pruebas de expiracion, firma y autorizacion.
- Verificacion de limites con transporte Kestrel.
- El timeout del proveedor no limita por si solo
  el tiempo de recepcion del cuerpo HTTP.
- El limite global no es distribuido.
- La variante OpenAPI Mock sigue siendo candidata.
- Conciliacion con DaRa y Ame pendiente.

No se autoriza navegacion real.
No se autoriza consumo real de Azure.
No se autoriza push, PR, merge ni despliegue.
Presupuesto adicional: 0 MXN.


## Resultado local Mock (2026-11-27)

Consultar [matriz de verificacion local](evidencias/mock-2026-11-27/matriz-pruebas-mock-local.md) y [evidencia de regresion](evidencias/mock-2026-11-27/README.md). Esta actualizacion no ratifica el contrato, las tareas de Azure ni los gates oficiales. Conciliacion DaRa/Ame y publicacion pendientes.
