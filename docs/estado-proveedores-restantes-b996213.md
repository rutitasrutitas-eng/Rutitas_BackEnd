# Estado de proveedores y módulos restantes (`b996213` / docs `ec7b1db`)

**Proyecto:** Rutitas Backend.
**Fecha:** 08/12/2026.
**Rama:** `feature/recurring-writes-vehicles`.
**SHA de código probado:** `b996213`.
**SHA documental de referencia:** `ec7b1db`.
**Alcance:** reporte de avance y bloqueos; no ratifica contratos, no crea funcionalidad nueva y no acredita proveedores reales.

## 1. Resumen

| Módulo | Adaptador implementado | Prueba aislada | Proveedor real acreditado | Contrato | Fuente definitiva |
|---|---|---|---|---|---|
| Azure Maps | Sí (`b996213`, origen `a8780c4`) | Sí, upstream controlado | **No** | MAPS-001 candidato | Configuración del entorno |
| Content Safety | Sí, sólo Mock (`EXPERIMENTAL_MOCK`) | Sí | **No** | CONTENT-SAFETY-001 candidato | Mock determinista |
| Recomendaciones | Motor y adaptador de laboratorio | Parcial (inventario de rutas) | **No aplica todavía** | Sin contrato de producto | Fixture sintético `ML04_PUBLIC_FIXTURE_V1` |
| PUSH/FCM | No | No | **No** | No existe | No decidida |

La etiqueta “implementado” significa código y pruebas locales; no significa habilitado por defecto, ratificado, desplegado ni validado con el proveedor real.

## 2. Content Safety

**Estado actual**

- Dos operaciones en el runtime: `POST /api/v1/moderation/text` y `POST /api/v1/moderation/image`.
- `ContentSafety:Enabled=false` por defecto. Con la bandera apagada las rutas no prestan el servicio; el runtime sólo admite `ContentSafety:Provider=Mock` y únicamente en `Testing`.
- El proveedor es `MockContentSafetyProvider`: determinista, sin clasificador real, con fixture de imagen aprobada y categorías Hate/Sexual/Violence/SelfHarm.
- La política candidata, el validador de imágenes (SkiaSharp/PNG/JPEG), el límite de cuerpo, el JSON estricto, la vinculación de decisión y el aislamiento están implementados y cubiertos por pruebas de la rama.
- Evidencia histórica del módulo: 181 casos Mock y 16 contratos documentales; PR #14 independiente, sin merge. En este incremento las cinco suites incluyen esas pruebas, pero no se ejecutó una regresión aislada del módulo.

**Lo que falta para acreditar el proveedor real**

- Contrato y política ratificados, incluida la clasificación de datos y retención de imágenes.
- Endpoint y credencial de Azure AI Content Safety autorizados; hoy no existe `AzureContentSafetyProvider` ni llamada real.
- Dictamen nativo de SkiaSharp, licencias, archivos malformados y aislamiento, aún pendiente según la evidencia del módulo.
- Cierre de la auditoría nativa y del PR #14; sin merge ni despliegue.

**Bloqueo exacto:** no hay autorización ni credencial para Azure AI Content Safety y el contrato sigue candidato. No se debe declarar moderación real ni producción.

## 3. Recomendaciones

**Estado actual**

- `POST /api/v1/recommendations/routes` existe sólo como laboratorio: exige `Recommendations:EnablePublicFixtureLab=true`, entorno `Testing`, Mongo local aislado `127.0.0.1:27030`, base `rutitas_ml04_<12 hex>`, worker de borrado apagado y petición desde loopback.
- La fuente es la colección sembrada `ml04_public_synthetic_trips`, con documentos `SYN-ML04-NNN` y `source=ML04_PUBLIC_FIXTURE_V1`. No lee viajes recurrentes reales, no acepta candidatos del cliente y devuelve `503` si la fuente falta o cambia.
- El motor aplica reglas de cercanía, dirección, horario, asientos y ventana de reserva; el modelo `trained-model.json` es opcional y el laboratorio no lo usa. El adaptador valida versión, límites y snapshot.
- **No hay pruebas unitarias específicas del motor ni del adaptador**; sólo la prueba de inventario que verifica que la ruta de laboratorio aparece cuando se habilita. Esto es una brecha de evidencia, no una aprobación.

**Lo que falta para una fuente definitiva**

- Decidir la fuente autoritativa: viajes recurrentes publicados y su ocupación, un read-model derivado, u otra colección aprobada. Hoy el fixture sintético no es fuente de producto.
- Definir visibilidad, elegibilidad de conductor/vehículo, ventana de reserva, autorización por actor y tratamiento de datos de ubicación.
- Crear contrato y pruebas de aceptación antes de exponer la ruta fuera del laboratorio.
- Añadir pruebas del motor: límites, orden, desempates, candidatos inválidos, snapshot y ausencia de fuente.

**Bloqueo exacto:** no existe decisión de fuente definitiva ni contrato de recomendaciones; el laboratorio no debe presentarse como funcionalidad de producto.

## 4. PUSH/FCM: cinco propuestas

No hay contrato, proveedor ni credenciales. Las siguientes operaciones son **propuestas no implementadas**; no se registran en el runtime ni se declaran disponibles.

| # | Operación propuesta | Propósito | Datos mínimos | Notas de contrato |
|---|---|---|---|---|
| P1 | `POST /api/v1/devices` | Registrar o actualizar el token FCM de un dispositivo del actor | `deviceId` opaco, token FCM, plataforma, versión de app | Autenticado; un token pertenece a un actor; upsert idempotente; token nunca en logs ni en respuestas |
| P2 | `DELETE /api/v1/devices/{deviceId}` | Revocar el token al cerrar sesión o desinstalar | `deviceId` | Sólo propietario; idempotente; revocación inmediata |
| P3 | `GET /api/v1/notifications` | Bandeja paginada de notificaciones | cursor, límite | Sólo propias; sin datos sensibles en el asunto; retención definida |
| P4 | `PATCH /api/v1/notifications/{notificationId}` | Marcar leída/no leída | estado | Sólo propietario; idempotente; sin cambio de contenido |
| P5 | `PUT /api/v1/notifications/preferences` | Preferencias por categoría y canal | categorías, push on/off | Consentimiento explícito; mínimo privilegio; no habilitar por defecto categorías sensibles |

**Eventos candidatos para los cinco envíos** (no operaciones nuevas): reserva confirmada, reserva cancelada, viaje cancelado, recordatorio de salida y cambio de estado de acreditación del vehículo. Cada evento debe llevar un `eventId` idempotente, deep link sin datos sensibles y reintento con límite; el contenido completo se consulta autenticado en la bandeja.

**Requisitos previos**

- Decisión de proveedor (FCM HTTP v1 u otro) y custodia de credenciales fuera del repositorio.
- Consentimiento, categorías, quiet hours, idioma y eliminación de tokens inactivos.
- Contrato OpenAPI, pruebas de autenticación/autorización, límites, idempotencia y fallos del proveedor.
- Aprobación humana de privacidad y notificaciones; hoy no existe.

**Bloqueo exacto:** no hay contrato ni credenciales de PUSH/FCM, y faltan decisiones de consentimiento y retención. No se implementó ninguna de las cinco operaciones.

## 5. Evidencia y límites

- Azure Maps: 951/951 pruebas locales en `test-results/maps-azure-b996213/`, con upstream controlado; 0 llamadas reales.
- Content Safety: código y pruebas del módulo presentes; 0 llamadas reales y 0 acreditación de proveedor.
- Recomendaciones: ruta de laboratorio aislada; 0 uso de fuente definitiva.
- PUSH/FCM: 0 código, 0 contrato, 0 credenciales.
- Sin push, merge, despliegue, recursos Azure, secretos nuevos ni cambios de infraestructura. `opencode.json` se preserva sin commit.
