# C08-01 — Primitivas experimentales de idempotencia

Contrato candidato: 41ce2b8965524085b19c4928f99bd761d90bb5b5. Alcance autorizado de 14 operaciones. Este incremento solo prueba HMAC-SHA256, vinculación, expiración y política de retención con claves sintéticas inyectadas. 23 casos unitarios previstos. No hay emisor HTTP ni persistencia, canonicalización Kotlin/C#, deduplicación de intentId, reemisión, custodia/rotación real, revocación persistente, DELETE-001, resultado transaccional ni autorización vigente implementados. El token firmado no concede autorización. AdmitCandidate requiere claim transaccional; ausencia de evidencia no prueba no ejecución. ReplayCandidate exige evidencia ligada a la clave y proyección actualmente autorizada. No usar en producto. El formato de token y las fronteras exactas son candidatos técnicos para revisión por Ulises y Ame. El horizonte de retención es mínimo, no autorización para borrar datos. No registrar secretos ni conectar a datos reales. REC/DELTA/BYRON oficiales NOT_RUN, Gate SDD-1 NO APROBADO. Sin merge, migración, Azure ni despliegue. 0 MXN.

## Resultado local - 01/12/2026

- C08-01: 23/23 pruebas aprobadas.
- Compilacion Release .NET 10 satisfactoria.
- C08-01.trx SHA256: 9C1FBE11F30F5B46E2FCB90A5A44CB0635DEB82445944130723D398E4EBB7054
- Primitivas experimentales de firma y expiracion.
- Sin emisor HTTP ni persistencia atomica.
- Pendiente revision Ulises y canonicalizacion Kotlin/C#.
- Sin escrituras conectadas.
- REC/DELTA/BYRON oficiales: NOT_RUN.
- Gate SDD-1 global: NO APROBADO.
