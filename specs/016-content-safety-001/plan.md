# CONTENT-SAFETY-001 - Plan

## Fase 1 - Preparacion documental

- Definir requisitos y restricciones.
- Proponer arquitectura desacoplada.
- Definir estados de moderacion.
- Elaborar contrato OpenAPI candidato.
- Preparar pruebas de contrato.
- Documentar limitaciones.

## Fase 2 - Simulacion

Sujeta a autorizacion de implementacion.

- Crear IContentSafetyProvider.
- Implementar MockContentSafetyProvider.
- Crear politica de decisiones determinista.
- Probar resultados y fallos simulados.
- Verificar autorizacion y aislamiento.

## Fase 3 - Integracion real

Bloqueada hasta autorizacion expresa.

- Confirmar recurso Azure existente.
- Confirmar version y disponibilidad de API.
- Verificar identidad y permisos efectivos.
- Confirmar limites y cuota del servicio.
- Establecer presupuesto y controles.
- Implementar adaptador real deshabilitado por defecto.

## Fase 4 - Integracion Android

- Revisar DTO y estados con Ame.
- Mostrar contenido pendiente sin publicarlo.
- Mostrar rechazo sin informacion interna.
- Controlar errores y duplicados.
- Conciliar pruebas conjuntas.

## Fase 5 - Revision y cierre

- Revision independiente de seguridad.
- Validacion de privacidad y retencion.
- Evidencias automatizadas.
- Aprobacion formal de coordinacion.

Ninguna fase futura se considera autorizada
por la publicacion de este documento.


## Actualizacion de ejecucion experimental

Fecha: 2026-11-27.

La autorizacion posterior permite exclusivamente
implementar, probar y preparar la publicacion del Mock.

Secuencia ejecutada:

1. Contrato candidato y automatizacion CI.
2. Proveedor sintetico y politica candidata.
3. Validacion HTTP y vinculacion de decisiones.
4. Decodificacion experimental de imagenes.
5. Endurecimiento estructural PNG y JPEG.
6. Regresion local y evidencias consolidadas.

Secuencia pendiente:

1. Conciliar las condiciones de auditoria nativa.
2. Verificar que el PR no active despliegues externos.
3. Publicar PR Draft dentro del alcance autorizado.
4. Ejecutar los cinco jobs existentes en Linux.
5. Obtener revision independiente.

No se amplian los permisos a fases Azure, Android,
publicacion productiva o despliegue.
