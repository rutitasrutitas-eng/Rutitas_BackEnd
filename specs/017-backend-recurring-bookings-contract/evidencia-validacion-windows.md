# Evidencia de validación v0.2 — Windows

Transcripción resumida de la salida aportada por Mark el 28/11/2026; no es un nuevo run ni un log firmado por CI.

```
SHA256: D2BB84D4FB0A4E000F101F6FAB49F508E51D6137F2F23E615286C25E672A5B3F
ZIP INTEGRITY: PASS
PACKAGE INTEGRITY: 8/8 PASS
STRUCTURAL CHECKS: PASS (11 proposed operations, 17 schemas)
POSITIVE JSON SCHEMA EXAMPLES: 14/14 PASS
NEGATIVE JSON SCHEMA EXAMPLES: 31/31 PASS
TIME ZONE EXAMPLE: NOT_RUN (local IANA data unavailable)
FULL OPENAPI SPEC VALIDATOR: PASS
NO HTTP, MONGODB, ROOM OR PRODUCTIVE TESTS EXECUTED
BACKEND-RECURRENT-05 VALIDATION COMPLETE
NO BACKEND CHANGES
NO MIGRATION
NO COMMIT / NO PUSH / NO PR / NO DEPLOY
```

Este anexo actualiza la evidencia previa `validation-results.txt` sin modificarla: el validador integral quedó PASS en Windows y la zona IANA NOT_RUN en Windows. Se conserva la comprobación de zona PASS reportada en el entorno de preparación. Los 50 REC siguen NOT_RUN. CI del nuevo PR aún pendiente.
