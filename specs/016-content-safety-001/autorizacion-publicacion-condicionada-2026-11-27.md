# CONTENT-SAFETY-001 - Publicacion experimental condicionada

Fecha: 2026-11-27.

Autoridad comunicada: DaRa, coordinacion del proyecto.

## Dictamen

PUBLICACION EXPERIMENTAL CONDICIONADA.
MERGE PENDIENTE.
PRODUCCION NO-GO.

## Alcance autorizado

- Commit local.
- Push de feature/content-safety-001-mock.
- Apertura de PR Draft independiente.
- Ejecucion de los cinco jobs existentes de CI.
- Correcciones tecnicas y pruebas adicionales.
- Actualizacion del mismo PR durante su revision.

## Condiciones previas al push y apertura del PR

Ulises debera confirmar:

1. Ausencia de automatizaciones externas de despliegue
   asociadas a la rama y al PR.
2. Capacidad de CI sin gastos adicionales.

Los workflows internos fueron revisados favorablemente.
Las integraciones externas requieren confirmacion humana.

## Controles obligatorios antes del merge

1. Auditoria de vulnerabilidades de componentes nativos
   de SkiaSharp 4.158.0, procedencia y versiones exactas.

2. Compatibilidad efectiva con .NET 10 en Linux.

3. Medicion de memoria total bajo concurrencia,
   incluyendo asignaciones nativas y liberacion de recursos.

4. Validacion de limites de concurrencia y rechazo
   seguro ante agotamiento de recursos.

5. Conciliacion documental de AGENTS y Constitucion
   mediante la autorizacion experimental posterior,
   sin ratificacion ni modificacion unilateral.

6. Confirmacion de funcionalidad deshabilitada por defecto
   y restringida al entorno Testing.

7. Verificacion del inventario proyectado de 370 casos
   distintos mediante CI completo.

Estos controles pueden completarse durante la revision
del PR Draft, antes de autorizar cualquier merge.

## Evidencia previa

- Regresion local consolidada: 208/208.
- Pruebas nuevas Mock: 170.
- Inventario historico: 200.
- Inventario proyectado CI: 370.
- Decodificador: 27/27.
- Gitleaks 8.30.1: PASS.
- Archivos originales revisados: 57/57.
- Auditoria NuGet: 0 vulnerabilidades conocidas detectadas.

## Restricciones

- Merge no autorizado.
- Despliegues no autorizados.
- Activacion productiva no autorizada.
- Consumo real Azure no autorizado.
- Modificaciones MongoDB Atlas no autorizadas.
- Presupuesto adicional: 0 MXN.

## Fecha objetivo

Fecha limite de entrega Backend comunicada por el
responsable del incremento: 2026-11-29.

La fecha objetivo no sustituye los controles de seguridad
ni las autorizaciones humanas pendientes.
