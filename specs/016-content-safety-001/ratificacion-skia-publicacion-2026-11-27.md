# CONTENT-SAFETY-001 - Ratificacion experimental

## Identificacion

- Fecha: 2026-11-27.
- Autoridad: Lider tecnico DaRa.
- Main oficial: ffe93e73381a556ba0ffff48172599fbfd4f51ce.
- PR #11: merge y revision independiente confirmados.
- CI posterior: Run 46066295382, cinco jobs exitosos.
- Evidencia Mock anterior: 158/158 pruebas locales.

## Autorizacion recibida

Se acepta favorablemente el resultado experimental local.

Se autoriza la incorporacion experimental de SkiaSharp,
condicionada a los siguientes controles:

1. Documentar versiones exactas y dependencias nativas.
2. Verificar estabilidad, mantenimiento y vulnerabilidades.
3. Documentar licencia MIT y avisos de terceros aplicables.
4. Comprobar compatibilidad con .NET 10 y Linux.
5. Auditar dependencias directas, transitivas y nativas.
6. Validar archivos corruptos, formatos falsificados,
   dimensiones, memoria y tamano decodificado.
7. Validar archivos maliciosos mediante fixtures controlados.
8. Eliminar metadatos innecesarios.
9. Mantener la funcionalidad deshabilitada por defecto.
10. Restringir su activacion a pruebas autorizadas.

## Dependencias actualmente candidatas

- SkiaSharp: 4.158.0.
- SkiaSharp.NativeAssets.Linux.NoDependencies: 4.158.0.

Las versiones deben verificarse contra los archivos del proyecto
y las fuentes oficiales. Su registro no acredita todavia
el cumplimiento de las condiciones tecnicas.

## Publicacion autorizada

- Commit de la implementacion experimental.
- Push de la rama independiente.
- Creacion de PR Draft.
- Incorporacion de codigo, contratos, SDD y pruebas.
- Evidencias y justificacion tecnica del decodificador.
- CI completo conservando los cinco jobs actuales.
- Reporte de casos distintos y regresiones anteriores.

## Restricciones

- Merge: NO-GO.
- Produccion: NO-GO.
- Consumo real de Azure: NO-GO.
- Cambios en infraestructura: NO-GO.
- MongoDB Atlas: sin modificaciones.
- DELETE-001 productivo: NO-GO.
- Datos personales reales: fuera del alcance autorizado.
- Presupuesto adicional: 0 MXN.

## Estado de cumplimiento

Autorizacion de dependencia: recibida con condiciones.
Autorizacion de publicacion experimental: recibida.

Auditoria de componentes nativos: pendiente.
Validacion en Linux: pendiente.
Licencias y avisos de terceros: pendientes.
Regresion posterior a sincronizacion: pendiente.
Revision independiente del nuevo PR: pendiente.

La ratificacion no equivale a certificacion de seguridad
ni a autorizacion de merge o despliegue.
