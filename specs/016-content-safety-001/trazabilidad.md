# CONTENT-SAFETY-001 - Trazabilidad

| Requisito | Escenarios |
|---|---|
| RF-CS-01 | CS-V01 a V03, V07 a V09 |
| RF-CS-02 | CS-V04 a V06, V10 a V12 |
| RF-CS-03 | CS-V01 a V06 |
| RF-CS-04 | CS-V21, V27, V28 |
| RF-CS-05 | CS-V22 a V24 |
| RF-CS-06 | CS-V17 a V19 |
| RF-CS-07 | CS-V30 |
| RF-CS-08 | CS-V25, V26 |
| RNF-CS-01 | CS-V13 a V15, V30 |
| RNF-CS-02 | CS-V25 |
| RNF-CS-03 | CS-V07 a V12, V29 |
| RNF-CS-04 | CS-V19, V20 |
| RNF-CS-05 | CS-V16 |
| RNF-CS-06 | CS-V25 |
| RNF-CS-07 | CS-V26 |
| RNF-CS-08 | CS-V01 a V06 |
| RNF-CS-09 | CS-V22, V25 |
| RNF-CS-10 | CS-V21 a V24, V27, V28 |

## Estado

Trazabilidad documental candidata.

No constituye evidencia de cumplimiento funcional,
seguridad aprobada o cierre formal de gates.


## Trazabilidad de implementacion experimental

| Capacidad | Artefacto principal | Evidencia |
|---|---|---|
| Proveedor sintetico | MockContentSafetyProvider.cs | ContentSafetyCoreTests |
| Politica candidata | ModerationPolicy.cs | ContentSafetyCoreTests |
| Texto | ContentModerationService.cs | ContentSafetyTextHttpTests |
| Unicode | ModerationTextValidation.cs | ContentSafetyUnicodeTests |
| JSON estricto | ModerationTextJsonConverter.cs | ContentSafetyStrictJsonHttpTests |
| Imagen | ImageModerationService.cs | ContentSafetyImageHttpTests |
| Decodificacion | SkiaImageContentValidator.cs | ContentSafetyImageValidatorTests |
| Estructura PNG | PngStructureValidator.cs | ContentSafetyImageValidatorTests |
| Estructura JPEG | JpegStructureValidator.cs | ContentSafetyImageValidatorTests |
| Vinculacion | ModerationBinding.cs | ContentSafetyDecisionTests |
| Reutilizacion | ModerationDecisionStore.cs | ContentSafetyImageDecisionTests |
| Limites HTTP | ModerationBodyLimitMiddleware.cs | ContentSafetyBodyLimitHttpTests |
| Fallos upstream | Servicios de moderacion | ContentSafetyProviderFailureHttpTests |
| Aislamiento | ContentSafetyRuntime.cs | ContentSafetyRuntimeTests |

Evidencia consolidada:
evidencias/mock-2026-11-27/README.md

Esta trazabilidad complementa la matriz documental
existente y no acredita todos los requisitos productivos.
