# Corrección de Gitleaks del PR #21

**Fecha:** 2026-12-09 (hora local, UTC-6).
**Rama:** `feature/backend-recurring-functional-01`.
**Alcance:** corregir el fallo de Gitleaks del PR #21 sin reescribir historial, sin push, sin merge a `main` y sin despliegue.

## Comando y resultado

Se reprodujo el escaneo de historial con la misma semántica del workflow:

```text
gitleaks git --redact=100 --exit-code 1 <raíz-del-repositorio>
```

| Momento | Commits escaneados | Hallazgos | Código de salida |
|---|---:|---:|---:|
| Antes de la excepción | 115 | 2 | 1 |
| Después de la excepción | 115 | 0 | 0 |

La ejecución local usó Gitleaks 8.30.1. El workflow fija `ghcr.io/gitleaks/gitleaks:v8.30.0`; se conservaron el mismo comando, la misma regla y el mismo alcance de historial completo.

## Hallazgos

Los dos hallazgos pertenecen a la regla `generic-api-key` y corresponden a la **misma constante `Secret`** en dos archivos de pruebas HTTP de idempotencia. La otra constante de esas pruebas, `SyntheticPassword`, no fue marcada por la regla.

| Archivo | Línea | Commit | Huella exacta |
|---|---:|---|---|
| `Rutitas.Api/tests/Rutitas.IntegrationTests/IdempotencyRecoveryProductHttpTests.cs` | 19 | `e01c92fb044cc3e97a540e867d15999cdad9d3af` | `e01c92fb044cc3e97a540e867d15999cdad9d3af:Rutitas.Api/tests/Rutitas.IntegrationTests/IdempotencyRecoveryProductHttpTests.cs:generic-api-key:19` |
| `Rutitas.Api/tests/Rutitas.IntegrationTests/IdempotencyKeysProductHttpTests.cs` | 18 | `f3162c378e0800880e801fd7d362c5de5caf41e8` | `f3162c378e0800880e801fd7d362c5de5caf41e8:Rutitas.Api/tests/Rutitas.IntegrationTests/IdempotencyKeysProductHttpTests.cs:generic-api-key:18` |

No se reproduce el valor de las constantes; los reportes se generaron con `--redact=100`.

## Verificación de origen

- `Secret` solo aparece en los dos archivos de pruebas anteriores. No aparece en `Rutitas.Api/Rutitas.Api`, en `appsettings*.json`, en otros proyectos ni en `main`.
- El historial que introduce ese valor se limita a `f3162c3` (emisión de credenciales) y `e01c92f` (recuperación C08), ambos commits de la rama del PR.
- En las pruebas, `Secret` se inyecta únicamente mediante `AddInMemoryCollection` como `Recurring:IdempotencyKeySecret` para el servidor en proceso.
- `TestApiFactory` declara una fixture completamente en memoria, no lee secretos de usuario y no toca Atlas; apunta `MongoDb:ConnectionString` a `127.0.0.1:1` y sustituye los repositorios por dobles.
- Las pruebas de idempotencia usan MongoDB local: `c08-recovery.runsettings` define `127.0.0.1:27018` y `127.0.0.1:27032`, no un servicio remoto.
- `SyntheticPassword` se usa solo para registrar e iniciar sesión con correos aleatorios `@example.test` contra el cliente HTTP en proceso; tampoco aparece en producción ni en configuración.
- El secreto real de `Recurring:IdempotencyKeySecret` se lee de configuración en `IdempotencyController`; la memoria y la trazabilidad indican que nunca se versiona. No hay una copia real en el repositorio.

Conclusión: ambas constantes son fixtures sintéticos de uso exclusivamente local. No se identificó una credencial real ni evidencia que requiera revocación.

## Excepción aplicada

Se agregó `.gitleaksignore` con las dos huellas exactas de la tabla. No se añadieron reglas, rutas, líneas base ni exclusiones globales. La regla `generic-api-key` permanece activa, de modo que cualquier valor nuevo o distinto seguirá siendo detectado.

## Evidencia local

- `test-results/gitleaks-before.json` (2 hallazgos, secretos redactados): SHA-256 `1FED4FDBD3D0B32973A2B1756B7308B7360D27F6BA078DE57E1ED3AE7C2C5CC3`.
- `test-results/gitleaks-after.json` (0 hallazgos): SHA-256 `37517E5F3DC66819F61F5A7BB8ACE1921282415F10551D2DEFA5C3EB0985B570`.

`test-results/` no se versiona. No hubo reescritura de historial, force push, merge a `main` ni despliegue.
