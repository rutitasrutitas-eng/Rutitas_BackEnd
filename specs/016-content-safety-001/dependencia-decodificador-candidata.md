# CONTENT-SAFETY-001 - Decodificador candidato

Fecha: 2026-11-27.
Estado: EXPERIMENTAL / RATIFICADO CON CONDICIONES.

## Dependencias candidatas

- SkiaSharp 4.158.0.
- SkiaSharp.NativeAssets.Linux.NoDependencies 4.158.0.
- Licencia principal: MIT.

## Justificacion

Decodificacion real de imagenes JPEG y PNG.
Compatibilidad prevista con Windows y Linux.
Validacion previa de dimensiones.
Procesamiento local sin servicios externos.

## Alternativas

System.Drawing.Common: descartado por limitaciones
de compatibilidad multiplataforma.

ImageSharp: no seleccionado por requerir una
evaluacion adicional de sus condiciones de licencia.

## Fuentes

https://github.com/mono/SkiaSharp
https://github.com/mono/SkiaSharp/blob/main/documentation/dev/packages.md
https://www.nuget.org/packages/SkiaSharp/4.158.0
https://www.nuget.org/packages/SkiaSharp.NativeAssets.Linux.NoDependencies/4.158.0

## Evidencia inicial

Restore y compilacion local aprobados.
Auditoria NuGet sin advisories encontrados
en los paquetes consultados.

La auditoria NuGet no garantiza ausencia de
vulnerabilidades en componentes nativos.

## Pendientes

- Decodificacion real de imagenes sinteticas.
- Pruebas de imagenes corruptas y truncadas.
- Limites de dimensiones y memoria.
- Verificacion de bibliotecas nativas en Linux CI.
- Revision de avisos de seguridad y licencias transitivas.
- Revision independiente y ratificacion de dependencia.

## Restricciones

Solo implementacion experimental en Testing.
Sin consumo de Azure.
Sin datos personales reales.
Sin despliegues.
Presupuesto adicional: 0 MXN.

Produccion: NO-GO.


## Actualizacion posterior a ratificacion

DaRa autorizo la dependencia experimental y la preparacion
de un PR Draft independiente el 2026-11-27.

Ver ratificacion-skia-publicacion-2026-11-27.md.

### Evidencias posteriores

- Cuatro paquetes SkiaSharp version 4.158.0.
- Dos dependencias directas y dos transitivas.
- Restore y compilacion .NET 10 Windows: PASS.
- Auditoria NuGet: 0 hallazgos conocidos.
- Inventario de 17 binarios nativos.
- Siete archivos originales de licencias y avisos.
- Decodificador: 27 casos aprobados.
- Validacion estructural PNG y JPEG.
- Eliminacion de texto PNG, comentarios JPEG y EXIF sintetico.
- Presupuesto nominal RGBA de 64 MiB.
- Regresion consolidada: 208/208.

Los pendientes de la seccion inicial constituyen
el estado historico anterior a esta actualizacion.

### Controles todavia abiertos

- Auditoria nativa y versiones de componentes incorporados.
- Procedencia y mantenimiento upstream.
- Validacion efectiva en Linux.
- Consumo total de memoria y concurrencia.
- Revision independiente de seguridad.

Las licencias se conservan en third-party/skiasharp-4.158.0/.
Las evidencias se conservan en evidencias/mock-2026-11-27/.

No se afirma ausencia de vulnerabilidades nativas.
No se autoriza merge ni despliegue.
