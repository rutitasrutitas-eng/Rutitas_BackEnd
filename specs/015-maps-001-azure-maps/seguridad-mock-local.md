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

## Revision de coordinacion — 01/12/2026 (PR #13)

- Testing: valores nominales ratificados de 10 consultas/minuto por usuario,
  5 recorridos/minuto por usuario y 100 solicitudes/minuto por instancia;
  timeout de proveedor 8 s. Los overrides existentes de Testing no se
  presentan como autorizacion para aumentar limites en una integracion.
- Los limitadores actuales son ventanas fijas en memoria por proceso y
  se reinician con el proceso. No garantizan cuotas distribuidas ni protegen
  por si solos el transporte, peticiones sin autenticar o ataques volumetricos.
- Cuerpo JSON de directions: 16384 bytes. El lector acotado mantiene la
  validacion de contenido; la feature de limite de cuerpo del servidor se
  ajusta antes de leer cuando esta disponible, sin elevar limites previos.
  Rechazo de aplicacion 400; transporte puede emitir 413 con formato propio.
  El timeout de 8 s corresponde al proveedor, no a recepcion HTTP lenta.
  Quedan fuera de este control los limites de proxy, cabeceras, request-line,
  conexiones, timeouts de recepcion y despliegue distribuido.
- La respuesta de search exige provider=mock incluso con items vacio;
  las ubicaciones requieren resultType=mock y los recorridos provider=mock.
  El contrato real de proveedor no se modifica.
- No registrar direcciones, coordenadas, tokens ni cuerpos. Se deshabilitan
  categorias Hosting.Diagnostics y HttpLogging del host completo, no solo
  MAPS, para evitar logs de URL/query y cuerpos en esas categorias. Es un
  cambio de observabilidad a revisar por seguridad. No reemplaza redaccion
  en proxies, agentes, trazas, otros proveedores de logging ni configuraciones
  externas; no se ha certificado ningun entorno futuro de despliegue.
- Pruebas agregadas/reforzadas: contrato Mock, ejemplos vacios y no vacios,
  rechazo de discriminadores ausentes o no Mock, logs con entradas sinteticas,
  transporte Kestrel loopback aislado. Resultados pendientes de ejecucion.
- Merge condicionado a CI actualizada y dictamen favorable de seguridad.
  Testing exclusivamente, sin Azure ni datos reales. Gate SDD-1 NO APROBADO.

## Evidencia de correcciones PR13 - 01/12/2026

- Maps-Final-Unit.trx: 36/36 PASS. SHA256: F165E52D81EFE16A1182561E10D387B1CF7AFCDA0F31F8BDA8C2B05768D937D5
- Maps-Final-Integration.trx: 95/95 PASS. SHA256: E0AF193CB8D6CA4C066C4CE9255E3EDB4CEAF0BDD017782E17E10478E9DC74A0

- Pruebas de contrato reportadas: 17/17 PASS.
- Total local reportado: 148/148.
- Compilacion Release .NET 10: PASS.
- Identificacion Mock en busquedas vacias.
- Privacidad de entradas sinteticas en logs.
- Limite HTTP comprobado con Kestrel aislado.
- Contratos Mock sincronizados.
- SHA256 contrato Mock: E3834D311ABBA6A697DC8204DCBD7FD80EB3355C6EFCA4C67A7DAC4E101D77FE
- Proveedor real sin modificaciones.
- Pendiente revision independiente de seguridad y CI.
- Sin consumo Azure ni despliegues.
- Merge condicionado a las autorizaciones de coordinacion.


## ULISES-001 — correccion de logging (candidata)

- Eliminados ambos filtros globales LogLevel.None de MapsRegistration.
- Redaccion previa a los sinks de eventos 1, 2 y 16 de Hosting.Diagnostics; otros eventos y categorias mantienen niveles y proveedores. Sin URL cruda, query, cabeceras ni cuerpo en esos eventos. HTTP logging opcional configurado solo para metodo, codigo y duracion.
- Auditoria HTTP estructurada para todos los modulos con plantilla de ruta, estado, traceId del servidor y duracion; errores de pipeline conservan tipo, no mensaje. Se mantiene el comportamiento de excepciones de la aplicacion.
- Dos pruebas adicionales sobre el host real de pruebas, captura de mensajes, campos y scopes; espera acotada de eventos de finalizacion antes de verificar la captura; regresion de las cinco suites.
- Alcance: proveedores ILogger y configuracion actual de nivel Information/Warning; no certifica logging Debug/Trace, proxies, DiagnosticSource, OpenTelemetry, agentes, otras configuraciones o destinos externos. Revisar esos limites antes de despliegue.
- MAPS Mock deshabilitado por defecto y Testing solamente; sin cambios en Program.cs, DELETE-001, contratos, autentificacion o proveedores. Dictamen Ulises pendiente. Sin merge ni despliegue.

- Rutitas.ArchitectureTests: 2/2 PASS; TRX SHA256 F6E56CB7781D06BD8AFDA01A654C0739B70E9A96406A304B9549694A0F57FA8D
- Rutitas.ContractTests: 9/9 PASS; TRX SHA256 9C9EA14F53FC7AE7EA1089A33956035857C766AA56BAE30B03869D042661D27A
- Rutitas.IntegrationTests: 192/192 PASS; TRX SHA256 51F6A858EB6DE0460864F5FDCE825B24D72F6D3EE512671EA30293CE33F68ED2
- Rutitas.SecurityTests: 26/26 PASS; TRX SHA256 E262DE0AF22F1BA5508A63295640D3112D8B449204C3B1814AF746FEAFAE8A44
- Rutitas.UnitTests: 74/74 PASS; TRX SHA256 55B5CBA805C4C2510204171DBD1CF357CDFE3DBE77FFBB9CB040E49672E77835
