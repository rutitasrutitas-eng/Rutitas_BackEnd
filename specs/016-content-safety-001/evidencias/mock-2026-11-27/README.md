# CONTENT-SAFETY-001 - Evidencia consolidada experimental

## Identificacion

- Fecha: 2026-11-27.
- Rama: feature/content-safety-001-mock.
- Base oficial: ffe93e73381a556ba0ffff48172599fbfd4f51ce.
- PR #11 integrado.
- CI historico de main: Run 46066295382, cinco jobs exitosos.
- Publicacion experimental autorizada por DaRa.
- Merge y produccion: NO-GO.

## Alcance implementado

- Proveedor MockContentSafetyProvider.
- Moderacion experimental de texto e imagen.
- Validacion estricta de solicitudes JSON.
- Autenticacion JWT y vinculacion de decisiones.
- Limites de solicitudes y rate limiting.
- Rechazo de respuestas invalidas del proveedor.
- Decisiones aprobadas, pendientes y rechazadas.
- Proteccion experimental contra reutilizacion de decisiones.
- Validacion estructural PNG y JPEG.
- Decodificacion y recodificacion mediante SkiaSharp.
- Funcionalidad deshabilitada por defecto.
- Activacion restringida al entorno Testing.

El identificador de moderacion no autoriza por si mismo
la publicacion de recursos reales.

## Regresion local consolidada

| Suite | Casos | Aprobados |
|---|---:|---:|
| Unitarias historicas | 38 | 38 |
| Unitarias nuevas Mock | 98 | 98 |
| Integracion HTTP Mock | 72 | 72 |
| Total local | 208 | 208 |

- Casos nuevos Mock: 170.
- Fallidas: 0.
- Omitidas: 0.
- Identificadores duplicados por suite: 0.
- Decodificador de imagen: 27 casos incluidos en las unitarias.

Los casos repetidos durante el desarrollo no incrementan
el inventario de pruebas distintas.

## Inventario historico y proyeccion CI

| Suite | Total esperado |
|---|---:|
| Arquitectura | 2 |
| Contratos .NET | 9 |
| Integracion | 167 |
| Seguridad | 26 |
| Unitarias | 136 |
| Contratos MAPS | 14 |
| Contratos Content Safety | 16 |
| Total | 370 |

El total de 370 representa la suma del inventario historico
de 200 casos y los 170 casos nuevos Mock.

Todavia no constituye una ejecucion conjunta aprobada.
La comprobacion definitiva corresponde al CI del PR Draft.

## Dependencias

Referencias directas:

- SkiaSharp 4.158.0.
- SkiaSharp.NativeAssets.Linux.NoDependencies 4.158.0.

Referencias transitivas:

- SkiaSharp.NativeAssets.Win32 4.158.0.
- SkiaSharp.NativeAssets.macOS 4.158.0.

Commit de procedencia declarado en los paquetes:

c332e46b6d5e127cc78a03807bd96300c3b6344e

Fuentes de referencia:

- https://www.nuget.org/packages/SkiaSharp/4.158.0
- https://github.com/mono/SkiaSharp/releases
- https://github.com/mono/SkiaSharp/security

## Auditoria de dependencias

- Restore con auditoria directa y transitiva: PASS.
- Vulnerabilidades conocidas detectadas por NuGet: 0.
- Binarios nativos inventariados: 17.
- Licencias y avisos preservados: 7.
- Licencia principal declarada: MIT.
- Compilacion .NET 10 Windows x64: PASS.
- Binario Linux x64 localizado.

Los avisos de terceros se conservan completos en:

third-party/skiasharp-4.158.0/

La ausencia de hallazgos NuGet no acredita ausencia de
vulnerabilidades en componentes nativos incorporados.

## Seguridad de imagenes

Controles experimentales comprobados:

- Firma y formato real.
- Limite de entrada de 4 MiB.
- Dimensiones maximas de 4096 x 4096.
- Presupuesto de pixeles RGBA de 64 MiB por decodificacion.
- Dos decodificaciones simultaneas como maximo.
- CRC y estructura basica de bloques PNG.
- Rechazo de bloques de animacion APNG.
- Rechazo de PNG y JPEG concatenados.
- Rechazo de segmentos JPEG con longitudes invalidas.
- Rechazo de dimensiones excesivas.
- Recodificacion de pixeles.
- Eliminacion comprobada de texto PNG, comentarios JPEG
  y descripcion EXIF sintetica.

## Riesgos residuales y controles pendientes

1. Auditoria de vulnerabilidades de componentes nativos.
2. Identificacion de versiones exactas de bibliotecas
   incorporadas estaticamente en libSkiaSharp.
3. Confirmacion de mantenimiento y procedencia upstream.
4. Ejecucion real del decodificador en Linux.
5. Medicion del consumo total de memoria bajo concurrencia.
6. Interrupcion efectiva de operaciones nativas prolongadas.
7. Validacion de todas las variantes de metadatos.
8. Pruebas de transporte real mediante Kestrel.
9. Integracion Android y publicacion autorizada de recursos.
10. Revision independiente de seguridad y privacidad.

El presupuesto de 64 MiB corresponde al buffer nominal de
pixeles, no a la memoria total del proceso.

TestServer emitio advertencias relacionadas con HTTPS y
las interfaces de limites de cuerpos HTTP. Los controles
de middleware fueron probados, pero estas pruebas no
sustituyen las validaciones de transporte real.

Los validadores estructurales no constituyen una barrera
de seguridad productiva exhaustiva.

## Evidencias originales SHA-256

full-unit.trx:

1B80F77D558CDFD2464044F40978AF966851E68E803326276DB97FEDE9F8328D

mock-http.trx:

61F6E13542DCC386D7D763EAA7E9DB679C0564A18688F36849E0AAB831D88C40

test-inventory.csv original:

D7C975048895A0998E68DDCA62A9C4E6CBE48C67FCC620218ACBBB62ED80D51C

Los TRX originales permanecen en el respaldo local.
Los inventarios documentales exportados pueden tener
huellas distintas por normalizacion de formato.

## Dictamen

Regresion experimental local: PASS, 208/208.

Publicacion mediante PR Draft: autorizada por DaRa,
sujeta a los controles y condiciones registrados.

Auditoria nativa: pendiente.

CI completo Linux: pendiente.

Merge: NO-GO.
Produccion: NO-GO.
Consumo real Azure: NO-GO.
Atlas: sin modificaciones.
Infraestructura: sin modificaciones.
Presupuesto adicional autorizado: 0 MXN.
