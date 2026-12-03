# CONTENT-SAFETY-001 - JWT security and SDK update

Fecha: 2026-11-27.

## Entorno local

SDK seleccionado: 10.0.404.
Runtime efectivo durante las pruebas: 10.0.15.
Plataforma: Windows x64.
Entorno de aplicacion: Testing.

Compilacion Release: PASS.
Advertencias de compilacion: 0.
Errores de compilacion: 0.

## CS-V14

| Endpoint | Caso | Resultado |
|---|---|---|
| text | Firma incorrecta | PASS |
| text | JWT expirado | PASS |
| image | JWT malformado | PASS |
| image | Firma incorrecta | PASS |
| image | JWT expirado | PASS |

Cada caso verifica una solicitud valida,
una solicitud rechazada con HTTP 401
y recuperacion con el JWT valido original.

No se devuelve moderationId ni el token
invalido en el cuerpo de la respuesta rechazada.

El caso preexistente de JWT malformado
para texto no fue duplicado.

Resultado:
- Total: 5.
- Aprobados: 5.
- Fallidos: 0.
- Omitidos: 0.

Evidencia TRX SHA256:
4A0B08F88B65199D9B3582645036B7DE7AF225F76EA8234ABDFABC6468E213BB

## Inventario acumulado

Casos locales distintos aprobados: 219.
Casos nuevos Content Safety Mock: 181.

Inventario CI proyectado:
- Unitarias: 142.
- Integracion: 172.
- Arquitectura: 2.
- Contratos: 9.
- Seguridad: 26.
- MAPS contractuales: 14.
- Content Safety contractuales: 16.
- Total: 381.

No representa una ejecucion conjunta de CI.

Matriz de 30 escenarios:
- PASS_MOCK: 20.
- PARTIAL: 9.
- NOT_RUN: 1.

## BYRON-002

Paquete:
Rutitas_BYRON_002_Native_Audit.zip

Archivos: 33.
Tamano: 110867 bytes.

SHA256:
4B3B933D3C0E74B9FC54A35E2BD53886606F4B678523DDB7AE33B17F089866D9

Dos hallazgos generic-api-key correspondian
a identificadores publicos Git verificados.

Los originales permanecieron intactos.
Solo se saneo la copia compartida.
No se introdujeron exclusiones globales.

Gitleaks final: sin hallazgos.
Integridad ZIP: PASS.

Envio del mensaje y archivo confirmado
por el responsable del Backend.

Revision independiente: PENDING.

## Limitaciones

TestServer no reproduce completamente
los limites de transporte de Kestrel.

La auditoria nativa permanece PARTIAL.

La actualizacion local del runtime no acredita
la correccion de las bibliotecas nativas Skia.

Compatibilidad Linux y regresion integral
continuan pendientes de CI autorizado.

Push: CONDITIONAL.
PR Draft: CONDITIONAL.
Merge: NO-GO.
Produccion: NO-GO.

Sin operaciones reales sobre Azure o Atlas.
Sin cambios funcionales.
Presupuesto adicional: 0 MXN.
