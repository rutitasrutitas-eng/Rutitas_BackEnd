# Rutitas · Notificaciones de viajes
**RUTITAS-PUSH-001.1 · v0.3 · perfil de interoperabilidad P1 para conformidad Ame–Mark–Ulises · 5 de diciembre de 2026 · LAB_SIMULATED_AUTHORIZED**

Base: contrato principal v0.3 y anexo Android de Ame del 5 de diciembre. Esta versión integra ambas aportaciones para ratificación. Ame valida Android, Mark el contrato y la persistencia, Byron la matriz y Ulises emite el dictamen específico. DaRa decide sobre la fase experimental. El dictamen del PR Android #18 corresponde a UNIT2. La base académica histórica comprende 22 HU y 91 puntos. PUSH queda fuera del lote remoto de siete operaciones.

## 1. Contrato HTTP

Prefijo /api/v1. Todos los endpoints requieren JWT activo, HTTPS y ambiente determinado por el servidor. Se adopta la secuencia explícita de Ame. El prefijo relativo D corresponde a /me/push-devices/{installationId}. Los desafíos son de control y nunca producen avisos de viaje.

| Método y ruta | Cuerpo / cabeceras específicas | Resultado |
|---|---|---|
| POST D/challenges | Start; Idempotency-Key K de la operación final | 202 Challenge. Devuelve identificador y vencimiento. El nonce solo llega al buzón de esa instalación. |
| POST D/challenges/{challengeId}/confirm | Confirm; mismo K | 200 Ticket. |
| PUT D | Put, K, X-Push-Proof, If-None-Match: * en alta o If-Match: ETag fuerte en actualización | 201 en alta, 200 en actualización; Device + ETag. Las preferencias se actualizan por este PUT completo. |
| POST D/recovery | Sin cuerpo; K y X-Push-Proof de propósito recovery | 200 Device + ETag de la asociación propia; lectura sin mutación. |
| DELETE D | Sin cuerpo; If-Match y sesión propietaria | 204; repetición sobre vínculo ausente o ajeno también 204 sin efectos. Revisión obsoleta del vínculo propio: 412. |

### Primera asociación, confirmación y reintento

Android crea UUID v4 fuera de respaldo y clave privada P-256 en Keystore. Para un PUT serializa una sola vez el JSON definitivo y guarda temporalmente esos bytes UTF-8. Start incluye su hash SHA-256, token vigente, clave pública y precondición exacta. En recovery usa el hash SHA-256 de cero bytes y precondición literal recovery. La operación lógica se identifica por ambiente, cuenta, sesión, instalación, propósito y K. El servidor guarda además huella de destino, clave pública, hash del cuerpo, revisión observada y precondición. Las fases start, confirm y commit usan espacios idempotentes separados.

El servidor crea un desafío de 32 bytes aleatorios (challengeId) y un secreto independiente de 32 bytes (nonce). Solo transmite challengeId y nonce al destino presentado; la respuesta HTTP de inicio comunica únicamente challengeId y caducidad. La instalación acepta únicamente un desafío que coincida con un inicio local pendiente. Si llega antes del 202, puede retenerlo hasta correlacionarlo dentro del TTL. En el simulador cada instalación accede exclusivamente a su buzón. Esto solo prueba el protocolo simulado.

**Formato firmado para interoperabilidad experimental (perfil P1).** El servidor fija los campos al emitir el desafío y Android verifica que correspondan a su intención local antes de firmar. El mensaje es ASCII, campos en el siguiente orden separados por un byte LF (0A), sin BOM, CR, espacios añadidos ni LF final. Campos variables sin saltos ni caracteres de control. El archivo transcript.bin adjunto es el ejemplo byte a byte:
1. Literal RUTITAS-PUSH-P1
2. Ambiente autorizado (Testing en esta fase)
3. accountRef (referencia opaca del servidor a la cuenta validada)
4. sessionRef (referencia opaca del servidor a la sesión JWT vigente)
5. installationId UUID v4 minúsculo
6. bindingRef (bindingId actual o literal NONE para alta inicial)
7. generation (decimal canónico sin ceros iniciales; 0 para alta inicial)
8. destinationDigest (SHA-256 hexadecimal minúsculo del token exacto en UTF-8, transitorio y sin logs; distinto de la HMAC privada de índice)
9. keyDigest (SHA-256 hexadecimal minúsculo del SPKI DER)
10. purpose (create, update o recovery)
11. Idempotency-Key UUID v4 minúsculo
12. precondition (asterisco, ETag fuerte exacto o literal recovery)
13. challengeId
14. nonce secreto recibido en el buzón asignado
15. bodySha256 sobre bytes exactos del PUT o cero bytes en recovery
16. expiresAtUtc (UTC yyyy-MM-ddTHH:mm:ssZ; vencimiento del desafío)

El 202 suministra los campos públicos fijados por servidor mediante un objeto context; nunca contiene nonce. El cliente compara su token, clave, instalación, propósito, K y precondición y enlaza el intercambio a la sesión que lo inició. Confirm envía firma ECDSA P-256 con SHA-256, ASN.1 DER en base64url sin relleno. El servidor verifica con la clave fijada y reconstruye el mensaje con la sesión autenticada y el desafío almacenado; rechaza cambios en cualquier campo. El comprobante idempotente solo permite recuperar un commit confirmado.

Confirm entrega un ticket opaco aleatorio de 32 bytes, válido 2 minutos y asociado al mismo contexto. El desafío vence a los 5 minutos, máximo tres verificaciones; aplicar los límites de inicio por destino y cuenta del laboratorio (3 y 6 por 10 minutos, respectivamente). Un confirm repetido con la misma operación y prueba devuelve el mismo ticket vigente, mediante un registro protegido de duración limitada; nunca emite dos permisos independientes por ese desafío.

**Orden de comprobación del PUT.** (1) Validar sesión, cuenta y ambiente. (2) Buscar comprobante por operación y K; comparar contenido, precondición original y huella del ticket presentado. Si el commit ya ocurrió y el vínculo, propietario y revisión resultante siguen vigentes, devolver el mismo HTTP, representación y ETag, incluso tras consumo o expiración del ticket. (3) Si no existe comprobante, verificar ticket fresco y sin consumir, clave, destino, cuerpo, precondición y autorización actuales. (4) Consumir ticket, aplicar mutación y guardar comprobante en una sola transacción. Dos solicitudes concurrentes solo pueden producir un commit. Ante resultado incierto consultar el comprobante. Un K con distinto contenido da 409; una sesión revocada, 401; una revisión superada, 412. Ninguna repetición restablece estado antiguo. Mantener comprobantes de laboratorio 24 horas; después se requiere reconciliación y prueba fresca. Nunca reaplicar una petición histórica sin ticket vigente. Al expirar el ticket antes del commit se devuelve 410 y se inicia operación nueva con K nuevo. Tras respuesta perdida se reintenta primero con el K y ticket originales.

### Recuperación, cambio de cuenta y operaciones tardías

La recuperación exige JWT de la misma sesión propietaria, clave de instalación fijada y prueba fresca del destino vinculado. El ticket recovery solo habilita lectura. Conservar huella del ticket consumido y comprobar sesión, vínculo y revisión actuales antes de reproducir una respuesta perdida. Si la revisión cambió, reiniciar la recuperación. Si falta la clave o cambió la cuenta, nunca revelar el ETag anterior. Una reinstalación genera clave y UUID nuevos; si el destino sigue activo en otra asociación, bloquear hasta baja legítima o expiración en servidor. Una sesión nueva realiza una asociación nueva después del cierre de la anterior.

Al salir sin red, Android elimina credenciales, asociación local, notificaciones visibles, navegación y tareas de A; solo conserva un marcador no sensible de revocación sin confirmar. B puede utilizar Rutitas con su propio login. El alta push de B espera hasta que Backend verifique expiración o revocación de A; nunca se usa el JWT de B para cerrar A. Tras ese cierre, B presenta desafío nuevo y obtiene bindingId propio; si reutiliza la instalación debe demostrar continuidad con la clave fijada. El servidor conserva la referencia mínima de continuidad necesaria para la reasociación conforme a la retención aprobada. Cada entrega o acción tardía se contrasta con la sesión y el vínculo vigentes, también antes de presentar o navegar. Un DELETE de A no tiene efecto sobre B. Los demás dispositivos conservan sus vínculos.

**Validaciones comunes.** HTTPS; JSON UTF-8 máximo 8 KiB; rechazar campos extra, duplicados, tipos coercionados y caracteres de control en identificadores. UUID v4 canónico; token opaco de 1–4096 bytes UTF-8, sin normalizar ni truncar. Idempotency-Key UUID v4; ETag opaco hasta 128 caracteres. Clave SPKI hasta 256 caracteres y firma DER hasta 128 caracteres base64url, ambas con validación criptográfica estricta. challengeId y nonce son 32 bytes aleatorios codificados base64url sin relleno (43 caracteres). Para avisos: máximo contractual 2 KiB UTF-8; eventId, resourceId y bindingId de 1–128 caracteres ASCII alfanuméricos, guion o guion bajo; tipos enumerados; fecha UTC con sufijo Z y vencimiento posterior. Token, credenciales, nonce y firma nunca van en logs.

### Esquema JSON de cuerpos (JSON Schema 2020-12)

Cada operación utiliza la definición indicada: PUT recibe Put y responde Device. Inicio recibe Start y responde Challenge. Confirmación recibe Confirm y responde Ticket. Recovery responde Device; los errores llevan Error. DELETE 204 carece de representación. Formatos uuid y date-time se validarán explícitamente. Los códigos permitidos para Error figuran en la tabla HTTP.

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$defs": {
    "Prefs": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "reservations",
        "trips",
        "incidents"
      ],
      "properties": {
        "reservations": {
          "type": "boolean"
        },
        "trips": {
          "type": "boolean"
        },
        "incidents": {
          "type": "boolean"
        }
      }
    },
    "Put": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "platform",
        "fcmToken",
        "preferences"
      ],
      "properties": {
        "platform": {
          "const": "android"
        },
        "fcmToken": {
          "type": "string",
          "minLength": 1,
          "maxLength": 4096
        },
        "preferences": {
          "$ref": "#/$defs/Prefs"
        }
      }
    },
    "Device": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "installationId",
        "bindingId",
        "status",
        "preferences",
        "updatedAtUtc"
      ],
      "properties": {
        "installationId": {
          "type": "string",
          "format": "uuid"
        },
        "bindingId": {
          "type": "string",
          "minLength": 1
        },
        "status": {
          "const": "active"
        },
        "preferences": {
          "$ref": "#/$defs/Prefs"
        },
        "updatedAtUtc": {
          "type": "string",
          "format": "date-time"
        }
      }
    },
    "Error": {
      "type": "object",
      "required": [
        "error"
      ],
      "additionalProperties": false,
      "properties": {
        "error": {
          "type": "object",
          "additionalProperties": false,
          "required": [
            "code",
            "message",
            "requestId"
          ],
          "properties": {
            "code": {
              "type": "string"
            },
            "message": {
              "type": "string"
            },
            "requestId": {
              "type": "string"
            }
          }
        }
      }
    },
    "Challenge": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "challengeId",
        "expiresAtUtc",
        "context"
      ],
      "properties": {
        "challengeId": {
          "type": "string",
          "pattern": "^[A-Za-z0-9_-]{43}$"
        },
        "expiresAtUtc": {
          "type": "string",
          "format": "date-time"
        },
        "context": {
          "type": "object",
          "additionalProperties": false,
          "required": [
            "environment",
            "accountRef",
            "sessionRef",
            "installationId",
            "bindingRef",
            "generation",
            "destinationDigest",
            "keyDigest",
            "purpose",
            "idempotencyKey",
            "precondition",
            "bodySha256"
          ],
          "properties": {
            "environment": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "accountRef": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "sessionRef": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "installationId": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "bindingRef": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "generation": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "destinationDigest": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "keyDigest": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "purpose": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "idempotencyKey": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "precondition": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            },
            "bodySha256": {
              "type": "string",
              "minLength": 1,
              "pattern": "^[!-~]+$"
            }
          }
        }
      }
    },
    "Start": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "purpose",
        "publicKey",
        "fcmToken",
        "bodySha256",
        "precondition"
      ],
      "properties": {
        "purpose": {
          "type": "string",
          "enum": [
            "create",
            "update",
            "recovery"
          ]
        },
        "publicKey": {
          "type": "string",
          "minLength": 1,
          "maxLength": 256
        },
        "fcmToken": {
          "type": "string",
          "minLength": 1,
          "maxLength": 4096
        },
        "bodySha256": {
          "type": "string",
          "pattern": "^[0-9a-f]{64}$"
        },
        "precondition": {
          "type": "string",
          "minLength": 1,
          "maxLength": 128
        }
      }
    },
    "Confirm": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "signature"
      ],
      "properties": {
        "signature": {
          "type": "string",
          "minLength": 1,
          "maxLength": 128
        }
      }
    },
    "Ticket": {
      "type": "object",
      "additionalProperties": false,
      "required": [
        "proofTicket",
        "expiresAtUtc"
      ],
      "properties": {
        "proofTicket": {
          "type": "string",
          "pattern": "^[A-Za-z0-9_-]{43}$"
        },
        "expiresAtUtc": {
          "type": "string",
          "format": "date-time"
        }
      }
    }
  }
}
```

| HTTP | Código | Acción Android |
|---|---|---|
| 400 | INVALID_REQUEST | Corregir formato o campos. |
| 401 | AUTH_REQUIRED | Descartar la operación de esa sesión. Reautenticar. |
| 403 | OPERATION_FORBIDDEN | Política global de la cuenta; respuesta independiente de la existencia de un dispositivo. |
| 404 | DEVICE_NOT_FOUND | Recurso inaccesible o inexistente, indistinguible en operaciones que necesitan leerlo. DELETE conserva su 204 opaco. |
| 410 | PROOF_EXPIRED | Desafío o ticket vencido sin resultado confirmado. Reiniciar con otra clave idempotente. |
| 413 | BODY_TOO_LARGE | Reducir el cuerpo al límite. |
| 409 | PROOF_REJECTED | Prueba inválida o contexto incompatible. Reiniciar bajo sesión vigente. |
| 409 | DEVICE_CONFLICT | Alta incompatible o clave reutilizada. Resolver la vinculación antes de reenviar. |
| 412 / 428 | STALE_REVISION / PRECONDITION_REQUIRED | Recuperar estado autorizado o suministrar la precondición. |
| 422 | INVALID_PREFERENCES | Corregir categorías o valores. |
| 429 / 503 | RATE_LIMITED / SERVICE_UNAVAILABLE | Respetar Retry-After y comprobar sesión antes de reintentar. |

## 2. Aviso versión 1 y comportamiento Android

Propuesta: mensaje de datos, con todos los valores de data como cadenas, para validar el vínculo antes de presentar contenido. El destino de transporte se resuelve exclusivamente en Backend. Ejemplo sintético del mapa data:

```json
{"schemaVersion":"1","eventId":"evt-lab-01","type":"RESERVATION_ACCEPTED","resourceId":"r-lab-01","bindingId":"b-lab-01","occurredAtUtc":"2026-12-05T18:00:00Z","expiresAtUtc":"2026-12-05T18:30:00Z"}
```

Los siete campos son obligatorios. Los identificadores son opacos y no vacíos. Las fechas son UTC y el vencimiento es posterior al origen. El catálogo cerrado de tipos figura en la matriz. Android descarta versiones o tipos desconocidos, avisos vencidos y vínculos ajenos. Persiste la deduplicación por ambiente, vínculo y eventId hasta superar el horizonte de reentrega. Utiliza un identificador estable para reemplazar una notificación repetida. En pantalla bloqueada muestra únicamente un aviso genérico sujeto al permiso y al canal.

**La fuente autoritativa del estado de una reserva o viaje es el Backend.** Al tocar el aviso, Android comprueba sesión y vínculo y solicita por HTTPS el recurso vigente. Si el usuario perdió acceso o el recurso desapareció, muestra un estado genérico. Sin conexión ofrece reintentar; nunca ejecuta una acción de reserva al tocar un aviso. Al expirar la sesión exige login y vuelve a evaluar el acceso. Al cambiar de cuenta limpia notificaciones, navegación pendiente y operaciones de la sesión anterior.

| Estado | Conducta prevista |
|---|---|
| Primer plano | Validar el evento y presentar una sola indicación. |
| Segundo plano | Procesar si el sistema permite la entrega; respetar POST_NOTIFICATIONS en Android 13+, preferencias y canales. |
| Proceso ausente | Si Android vuelve a iniciar el proceso para entregar el mensaje, recuperar el vínculo persistido antes de presentar. Al abrir manualmente, consultar el estado actual. |
| Detención forzada por el usuario | Recepción sin garantía. Tras reapertura, resincronizar sesión, token y recursos. |
| Sin red durante logout | Limpiar localmente de inmediato. La revocación remota solo queda confirmada al obtener evidencia del servidor. Se cancelan las tareas de A; solo persiste el marcador local de revocación sin confirmar. |

## 3. Backend, entrega y privacidad

MongoDB conserva un vínculo activo por (ambiente, instalación) y una huella de token activa única por ambiente. Cifrar el token recuperable y emplear HMAC con clave separada para el índice. Guardar versión del token, referencia de sesión interna, preferencias y última sincronización. Credenciales fuera del repositorio y APK, separadas por entorno. Propuesta de retención para laboratorio: purgar el token al desvincular o invalidar, barrer inactivos tras 30 días y conservar metadatos sintéticos de intentos 7 días. Ulises debe ratificar plazos y rotación. Excluir JWT, tokens, nombres y ubicaciones de payloads y evidencias.

La operación de negocio y el evento Outbox se confirman en una misma transacción. El entorno de prueba requiere MongoDB con transacciones disponibles. Si falla la transacción no hay evento despachable. Ante resultado incierto, reconciliar por clave de operación y eventId antes de recrear trabajo. Un evento solo puede originarse desde un flujo de negocio autorizado.

El trabajador resuelve destinatarios en el servidor y crea como máximo una entrega por (ambiente, evento, destinatario, instalación, vínculo). Reclama mediante actualización atómica con vencimiento de lease y contador de generación. Solo el dueño de la generación vigente finaliza el intento. Antes de cada envío revalida la sesión, permiso sobre el recurso, vínculo, preferencias y TTL. Una revocación posterior al despacho puede coincidir con un mensaje en tránsito: Android vuelve a comprobar el contexto. Tras caída entre envío y confirmación puede haber reenvío con el mismo eventId.

**Estados observables:** evento confirmado → trabajo pendiente → intento → aceptado por proveedor, expirado, suprimido o fallo definitivo. La recepción, presentación y apertura solo se acreditan con observación específica del dispositivo. No se infieren del identificador de envío. Un proveedor simulado solo acredita el comportamiento contractual.

**Parámetros propuestos para simulación.** Máximo 4 intentos por entrega; espera de 1, 2 y 4 minutos con variación aleatoria y respeto a Retry-After si es mayor. TTL de 30 minutos para reservas, 60 para cancelación, reprogramación o incidencia; recordatorio hasta la salida o 15 minutos, lo que ocurra primero. Límite de laboratorio: 6 intentos por instalación y 12 por cuenta por minuto, compartidos entre workers. Al saturarse se difiere dentro del TTL. UNREGISTERED desactiva solo la versión usada; un error de payload se investiga sin borrar tokens. Errores de credencial o proyecto suspenden el emisor afectado. Parámetros y prioridades pendientes de ratificación.

## 4. Matriz provisional para Byron

Fuente HU: Rutitas_Actividad_4_ACTUALIZADA_03-12.xlsx, hoja 07 Historias de usuario, A4:K25. Los criterios siguientes corresponden a la ampliación propuesta. Byron debe contrastarlos con sus seis historias y criterios originales. Ninguna fila suma puntos al corte histórico.

| Caso / tipo v1 | HU relacionadas | Evento y destinatario propuestos | Pantalla y criterio observable | Dependencia |
|---|---|---|---|---|
| Solicitud · SEAT_REQUESTED | HU-14 y HU-15 | Solicitud confirmada → conductor responsable | Solicitudes del conductor; solo él puede abrir la solicitud vigente | Flujo autorizado de solicitud y asignación del conductor |
| Resolución · RESERVATION_ACCEPTED / RESERVATION_REJECTED | HU-15, HU-14 | Decisión confirmada → pasajero solicitante | Mi reserva; el detalle muestra la decisión actual y descarta un aviso anterior | Transición real de aceptación/rechazo |
| Cancelación · TRIP_CANCELLED | HU-12 y HU-17, parciales | Viaje cancelado → participantes afectados con acceso | Detalle del viaje; muestra cancelación y excluye a terceros | Definir cancelación de viaje. HU-16 cubre cancelación individual de reserva |
| Reprogramación · TRIP_RESCHEDULED | HU-12 y HU-17, parciales | Cambio confirmado → participantes autorizados | Detalle del viaje; tras dos cambios muestra el horario más reciente | Operación de reprogramación y audiencia aprobadas |
| Recordatorio · TRIP_REMINDER | HU-17, parcial | Vence recordatorio de salida vigente → participante con preferencia activa | Próximo viaje; se suprime si ya salió o se canceló | Planificador y política de anticipación |
| Incidencia · TRIP_INCIDENT | HU-18, parcial | Incidencia apta para comunicar → destinatario definido por su política de acceso | Detalle autorizado; aviso genérico, sin texto del reporte | Byron y Ulises deben definir audiencia, severidad y visibilidad antes de habilitar |

## 5. Plan de implementación y pruebas posteriores a autorización

1. Mark y Ame fijan ejemplos de contrato y precondiciones. Mark prepara índices y repositorio; Ame, sincronización y almacenamiento por vínculo. Salida esperada: alta repetida, token obtenido antes/después de login, dos dispositivos y tres preferencias con resultados HTTP reproducibles.
2. Mark prepara Outbox y emisor simulado con reloj controlable y dos workers. Provocar rollback, caída tras aceptación, pérdida del lease, duplicado, 429, 503, vencimiento y rechazo de token antiguo tras rotación. Esperado: ningún envío por rollback, ninguna baja del token nuevo, intentos acotados y un único aviso visible.
3. Ame y Mark prueban A → B sobre un mismo teléfono, logout con DELETE fallido, renovación tardía, red caída y sesión expirada. Probar también intento de alta sin prueba de posesión. Esperado: B conserva su asociación; recibe solo avisos de su vínculo; acceso al detalle siempre autorizado.
4. Ame prueba permisos denegados, canales, primer/segundo plano, proceso ausente, detención forzada y navegación offline con mensajes sintéticos. Distinguir simulación de evidencia de transporte real. Ulises revisa que una configuración Testing nunca pueda usar destinos o credenciales Production.
5. Byron registra por caso versión, ambiente, evento sintético, resultado esperado/observado y evidencia redactada. Todos los escenarios están NOT_RUN. Para FCM real se requiere autorización independiente después de acreditar controles, costos y límites.

## 6. Dictamen específico pendiente

**Dictamen recibido:** propuesta preliminar de infraestructura y seguridad de Ulises y conformidad preliminar de Coordinación. **Dictamen específico solicitado sobre v0.2 y las resoluciones de v0.3: pendiente de emisión por Ulises.** Su dictamen de PR #18 se limita a UNIT2. Para completar esta misma versión, registrar fecha, versión revisada, decisión, condiciones y referencia a la evidencia de Ulises.

| Responsable | Decisión que falta documentar |
|---|---|
| Ame y Mark | Ratificar interoperabilidad de firma, pérdida de clave, recuperación de ETag, límites y tratamiento de avisos en tránsito. |
| Ulises | Revisar suplantación y abuso del desafío, aislamiento de buzones, rotación de claves de cifrado/HMAC, plazo de 30 días para instalaciones inactivas y 7 días para metadatos sintéticos, contenido en pantalla bloqueada, aislamiento de ambientes y costo incremental de $0 MXN. |
| Byron | Validar los seis cruces con criterios originales, público autorizado y dependencias experimentales. |
| DaRa | Resolver si procede la fase simulada después de los dictámenes. |

**Pruebas de tickets previstas (NOT_RUN).** Perder respuesta de confirm: recuperar el mismo ticket vigente. Perder respuesta del PUT: obtener el mismo resultado con ticket consumido y K original. Dos PUT concurrentes: un solo cambio. Ticket vencido sin commit: 410. K reutilizado con cuerpo distinto: 409. Ticket recovery en PUT: rechazo sin cambios. Logout después del commit: no reproducir la respuesta a otra sesión.

**Casos adicionales del simulador.** Dos buzones y dos claves independientes; UUID/token conocidos por otro cliente sin acceso al buzón; nonce repetido, expirado o de otro ambiente; ETag perdido con y sin clave; conflicto durante recuperación; petición de A tras alta de B; mensaje antiguo tras logout offline; dos instalaciones del mismo usuario; valores al límite y un byte por encima. Esperado: solo la combinación autorizada cambia el vínculo. Registrar resultados por separado cuando se autorice; actualmente NOT_RUN.

Referencias técnicas: [Android Keystore](https://developer.android.com/privacy-and-security/keystore) · [recepción en Android](https://firebase.google.com/docs/cloud-messaging/android/receive-messages) · [errores de FCM](https://firebase.google.com/docs/cloud-messaging/error-codes).


## Decisión de fase y transición acotada
DaRa autorizó PUSH-001.3 con emisor simulado, Mongo aislado y ramas independientes. Seguridad PUSH-001.2: FAVORABLE CON CONDICIONES sobre el borrador 61982672…ac99. El perfil P1 aquí fijado requiere cotejo conjunto antes de implementar los mecanismos afectados. Para la simulación se propone vínculo con lease máximo de 10 minutos desde la última prueba válida de A, limitado además por expiración JWT. El reloj es de servidor. Renovar exige prueba fresca de instalación y destino; JWT o trabajo pendiente solos no renuevan. B puede usar la app inmediatamente. B espera el plazo residual o revocación confirmada y presenta prueba fresca con la clave fijada. En una transacción CAS por instalación y generación se retira A, invalida sus tickets, se conserva una sola asociación y se asigna nueva generación y bindingId a B. Ante carrera se relee y se exige nueva prueba. Un ticket antiguo no reactiva A. Probar con reloj controlado y dos requests concurrentes. El plazo de diez minutos es una decisión a ratificar por Ame y Ulises; aplica solo al experimento.

Aplican DEC-PUSH-01…07 de DaRa. Resolución de solicitud: solo pasajero solicitante. Solicitud: solo conductor propietario. Cancelación o reprogramación confirmadas: pasajeros con reservas vigentes afectadas. Recordatorio: 30 minutos antes para conductor y pasajeros confirmados, recalcular al reprogramar, suprimir tras cancelación y evitar retroactividad. Incidencias: solo confirmadas y operativamente relevantes, para afectados autorizados. Aplicar PUSH-AC-01 a todos los casos. PR Android #18 integrado; lote HTTP remoto UNIT2 reportado por Uli. La acreditación Android/.NET PUSH continúa pendiente.
