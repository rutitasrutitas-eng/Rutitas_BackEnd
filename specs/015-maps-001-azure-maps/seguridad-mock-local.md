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
