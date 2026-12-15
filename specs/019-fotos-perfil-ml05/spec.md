# Spec 019 — Fotos de perfil privadas (ML05)

**Estado:** documentada **retroactivamente** el 15/12/2026 a partir del código del candidato `175e15f`. Los endpoints existían sin spec propia (solo la moderación de imagen de la spec 016); esta spec registra el contrato implementado y probado, no un diseño nuevo.

## Alcance

Una foto de perfil por cuenta, privada (solo su dueño la lee), moderada antes de guardarse.

| Operación | Descripción | Respuestas |
|---|---|---|
| `PUT /api/v1/users/me/photo` | Sube o reemplaza la foto. `multipart/form-data` con **un solo** archivo en el campo `image`, sin otros campos. | `200` foto guardada · `400` solicitud inválida · `401` sin sesión · `413` mayor a 4 MiB · `415` formato distinto de JPEG/PNG · `422` `PHOTO_POLICY_REJECTED` (moderación) · `429` límite · `503` proveedor o almacenamiento no disponible (falla cerrada) |
| `GET /api/v1/users/me/photo` | Devuelve la foto propia. | `200` bytes con su `Content-Type` · `401` · `404` sin foto · `503` |
| `DELETE /api/v1/users/me/photo` | Elimina la foto propia. | `204` · `401` · `503` |

## Requisitos

- **RF-01** Autenticación JWT obligatoria; la cuenta y la sesión salen del token, nunca del cliente.
- **RF-02** Solo JPEG o PNG, hasta 4 MiB; se valida la **estructura real** del archivo, no solo el `Content-Type`.
- **RF-03** Moderación de imagen (spec 016) **antes de persistir**; rechazo → `422`, proveedor no disponible → `503` y no se guarda nada.
- **RF-04** Un rechazo o una revisión pendiente **conserva la foto anterior**.
- **RF-05** Almacenamiento privado (Azure Blob privado en la nube; almacén local equivalente solo en Testing); identificadores aleatorios de 32 hex.
- **RF-06** Respuestas con `Cache-Control: no-store`.
- **RF-07** Límite de tasa compartido con la moderación de imagen (`moderation-image`).

## Pruebas que la cubren

- `ProfilePhotoHttpTests` (integración, MongoDB real): subida, reemplazo, rechazo y pendiente que conservan la foto anterior.
- `LocalPrivatePhotoHandlerTests` (unitarias): almacén local y formato de identificadores.
- `EndpointSecurityMatrixTests` (seguridad): las tres operaciones exigen autenticación, responden `401` sin credenciales y llevan cabeceras OWASP.
