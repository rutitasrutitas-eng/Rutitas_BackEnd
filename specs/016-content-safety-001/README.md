# CONTENT-SAFETY-001

## Estado

- Especificacion: CANDIDATE
- Arquitectura: CANDIDATE
- Implementacion: EXPERIMENTAL_MOCK / TESTING_ONLY
- Integracion Azure: NOT_RUN
- Produccion: NO-GO
- Presupuesto adicional autorizado: 0 MXN

## Objetivo

Preparar un mecanismo centralizado de moderacion
de textos e imagenes para Rutitas.

La aplicacion Android no debe consumir directamente
Azure AI Content Safety ni almacenar sus credenciales.

## Alcance

- Fotografias de perfiles.
- Fotografias de vehiculos.
- Descripciones de usuarios.
- Descripciones de vehiculos.
- Resenas y valoraciones escritas.

## Documentos

- spec.md
- plan.md
- tasks.md
- arquitectura.md
- seguridad.md
- politica-moderacion.md
- matriz-pruebas.md
- trazabilidad.md
- memoria-content-safety.md

## Restricciones

Sin llamadas reales a Azure.
Cambios Backend limitados al Mock autorizado. Sin cambios Android.
Sin modificacion de infraestructura.
Sin merge ni despliegue productivo.


## Estado actualizado - 2026-11-27

- PR #10 documental integrado.
- PR #11 de automatizacion de contratos integrado.
- CI de main Run 46066295382: cinco jobs exitosos.
- Mock experimental implementado y deshabilitado por defecto.
- Regresion local consolidada: 208/208.
- Casos nuevos Mock: 170.
- Ratificacion condicionada de SkiaSharp recibida.
- PR Draft experimental autorizado.
- Auditoria nativa y CI Linux pendientes.
- Merge, Azure real y produccion: NO-GO.

## Evidencias y decisiones posteriores

- [Autorizacion Mock](autorizacion-mock-2026-11-27.md)
- [Ratificacion SkiaSharp](ratificacion-skia-publicacion-2026-11-27.md)
- [Decodificador experimental](dependencia-decodificador-candidata.md)
- [Evidencia consolidada](evidencias/mock-2026-11-27/README.md)

El contrato continua siendo candidato para la integracion real.
Los resultados Mock no autorizan publicacion de recursos reales.
