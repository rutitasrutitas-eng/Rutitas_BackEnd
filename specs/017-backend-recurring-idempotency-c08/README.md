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


## C08-02 - Canonicalizacion candidata (01/12/2026)

Algoritmo `rutitas-command-0.3` (propuesta; no RFC 8785): SHA-256 hexadecimal minusculo de bytes UTF-8 sin BOM del objeto canonico con campos `contract`, `method`, `operation`, `path`, `payload`, `resourceId` en ese orden. El contrato es la cadena `0.3`. Metodo y ruta se derivan de la operacion y del ID opaco; no se toman de texto de URL arbitrario. CREATE_PUBLICATION requiere resourceId ausente, representado como null en el sobre. CANCEL_BOOKING no admite cuerpo, payload null. Las otras operaciones requieren cuerpo JSON objeto. La autoridad debe vincular ademas cuenta y entorno en C08-01; no vienen del JSON del cliente.

- Orden de nombres de propiedades por unidades UTF-16 ordinales, comparacion sensible a mayusculas. Rechazar duplicados incluso mediante escapes o anidacion.
- Arreglos conservan orden. Ausencia y null no se equiparan; tampoco se normalizan Unicode NFC/NFD o espacios dentro de strings. Si el DTO permite valores equivalentes con representaciones distintas, esta propuesta las puede tratar como intenciones distintas; confirmar reglas de defaults y dias con Ame/DaRa.
- Strings: comillas y barra inversa escapadas, U+0000 a U+001F como `\u` mas cuatro digitos hex minusculos, resto Unicode literal; UTF-8 y pares sustitutos validos. Sin escapes opcionales adicionales.
- Numeros: decimal exacto desde lexema, sin conversion a double, sin exponente en salida, sin ceros finales fraccionarios ni cero negativo. Maximo 128 digitos de mantisa y exponente absoluto 128. No se promete equivalencia entre numeros distintos redondeados por Kotlin/C#.
- Cuerpo maximo 65536 bytes, profundidad 32, salida maximo 262144 bytes; limites experimentales pendientes de conciliacion. Rechazar BOM, JSON malformado, comentarios y comas finales. Aplicar validacion DTO estricta y limites por operacion ANTES de aceptar una huella; esta primitiva no valida esquemas ni campos desconocidos ni autoriza mutaciones. Android debe persistir el cuerpo exacto validado y su huella, no reconstruir desde doubles o defaults cambiantes.
- `canonical-vectors.json` contiene casos positivos y negativos. Algunos payloads son deliberadamente fragmentos de prueba del codificador, NO solicitudes validas OpenAPI. Las huellas esperadas se calculan con una referencia Python independiente sobre decimales exactos. Ejecutar los mismos vectores en Kotlin antes de declarar interoperabilidad.
- Recuperacion: C08-01 sigue devolviendo AdmitCandidate solamente como elegibilidad, NO permiso de ejecutar; necesita emision durable por intentId y claim atomico de credencial. Ausencia de evidencia nunca demuestra no ejecucion. No reemitir automaticamente ante incertidumbre. Replays terminales requieren autorizacion actual. No hay emisor HTTP, persistencia de resultados, migraciones ni registro DI.

C08-02: 37 pruebas previstas (18 vectores positivos, 16 negativos y 3 controles adicionales). Kotlin, seguridad independiente y persistencia atomica pendientes. REC/DELTA/BYRON oficiales NOT_RUN. Gate SDD-1 NO APROBADO.

## C08-02 - Evidencia final

- Correccion CS1503 aplicada.
- Regresion C08: 60/60 PASS.
- 23 casos anteriores y 37 nuevos.
- C08-02-Final.trx SHA256: 5A6E2C3FD0CD6FB69834B3D727083C755D3A57A62D3A232737AED8781DE339B6
- Canonicalizacion candidata C# validada localmente.
- Validacion Kotlin independiente pendiente.
- Sin emisor HTTP ni persistencia atomica.
- Sin escrituras conectadas.
- Gate SDD-1 global: NO APROBADO.


## C08-03 — Registro persistente experimental

- Ledger MongoDB aislado, metadatos sintéticos exclusivamente; sin token en claro ni respuesta de negocio.
- Identidad de intención por cuenta, entorno e intentId; índice único de digest de credencial; iniciar índice antes de cualquier escritura.
- Registro y admisión CAS en un documento, sin reemisión automática; un reclamo pasa a UNRESOLVED, sin vencimiento para reasignación.
- Resultado terminal sintético vinculado al reclamo; referencia recuperable durante 7 días; purga explícita de terminales a partir de max(expiración, terminal)+30 días.
- Ausencia o discrepancia no autoriza ejecución ni acredita no ejecución. Una credencial vencida no se registra ni reclama.
- No se emite JWT ni credencial HTTP, no hay custodia de secretos ni recuperación de una credencial perdida durante la emisión. No se verifica la credencial real en este adaptador de metadatos.
- No se vincula el resultado terminal con una transacción de negocio: sigue pendiente la unidad atómica reserva/capacidad/resultado y tratamiento de commit ambiguo real. No usar este ledger para escrituras conectadas.
- Revisión de privacidad/DELETE-001, autorización actual, firma/rotación/revocación, recuperación de emisión, canonicalización Kotlin y aceptación oficial pendientes.
- Ocho pruebas de integración sintética previstas; CI y resultados locales por ejecutar.
- Gate SDD-1 global NO APROBADO. Sin cambios en Program.cs, contratos, Azure, Android, producción o bases históricas.

## C08-03 - Evidencia local

- Integracion MongoDB sintetica: 8/8 PASS.
- C08-03.trx SHA256: D2BB332264C7E035EE5CAEB3CAC03CE1831AD5BDBB4A18BDBCC59E32F9CC49FC
- Loopback y replica set local verificados.
- Total acumulado C08: 68 casos aprobados.
- Sin transaccion de negocio ni emisor HTTP.
- Sin escrituras conectadas.
- REC/DELTA/BYRON oficiales: NOT_RUN.
- Gate SDD-1 global: NO APROBADO.


## C08-04 — Laboratorio transaccional de reservas

- Se reutiliza el ledger C08-03 mediante un overload que participa en una transacción MongoDB activa. El reclamo UNRESOLVED permanece fuera de esa transacción.
- Colecciones de laboratorio: viajes de un asiento, reservas y referencias terminales. El débito/restitución, reserva y resultado terminal comparten la transacción con snapshot/majority; los reintentos del driver no generan efectos externos.
- Ocho escenarios nuevos, más regresión de ocho pruebas C08-03. Los estados sintéticos NO_SEATS, DUPLICATE, ALREADY_CANCELLED y NOT_FOUND no son contratos HTTP ni códigos oficiales.
- Prueba de respuesta descartada después de commit conocido; NO prueba commit ambiguo real. Abortos dejan el reclamo irresuelto; no existe recuperación definitiva ni reemisión automática.
- No integra reglas de A/B/C, autorización JWT real, condiciones/versiones, cancelación global, horarios, capacidad multi-asiento, nueva reserva tras cancelar, emisión ni persistencia de respuestas reales. Sin DI/HTTP ni acceso a datos reales.
- Evidencia experimental para revisión Mark/Byron/Ulises; no sustituye REC/DELTA/BYRON oficiales, que permanecen NOT_RUN. Gate SDD-1 global NO APROBADO.

Evidencia local C08-03/04: 16/16 PASS; 8 casos nuevos; C08-04.trx SHA256: C05D2ABE64D6FAD29F17FFA8DE7DF8655D5C07B3F298E7C535D868CA0B9A02E4.


## C08-05 — Emisión y recuperación de credenciales (laboratorio)

- Integra la firma C08-01, huella C08-02 y ledger C08-03: persistir metadatos, kid, nonce y digest antes de devolver una credencial sintética. Reconstrucción determinista con el mismo formato v1, tiempo, nonce y clave original; comparar digest y verificar firma. No almacenar token completo ni material de clave. No registrar secretos.
- Dos entradas aisladas: emisión explícita de intención nueva (deduplicación por cuenta/entorno/intentId y binding) y recuperación sin creación. Una intención ausente o purgada en recuperación permanece UNKNOWN; no es prueba de no ejecución. No llamar a emisión nueva para recuperar una intención incierta. El contrato permite reconocimiento finito del intentId; el cliente debe conservar su intención y credencial.
- Recuperación de emisión únicamente dentro de 24 h, incluso si ya se reclamó la clave; recuperar la credencial no concede permiso de ejecutar. No renovar por expiración ni rotación. El resolver sintético decide si el kid anterior está disponible/revocado. No garantiza rotación concurrente ni custodia real. No cambiar formato v1/serialización sin versionado y compatibilidad.
- El argumento de autorización representa un hecho sintético inyectado, no JWT/autoridad real. El adaptador no está registrado. Excepciones de comunicación no disparan nueva emisión automática. La pérdida de respuesta se simula descartando la credencial emitida; no es inyección de commit ambiguo real.
- Diez escenarios nuevos de MongoDB sintético: recuperación, concurrencia, conflicto, autorización, rotación, expiración, ausencia, corrupción, almacenamiento y purga/legacy. Pendientes autoridad real, emisor HTTP, revisión Ulises/Byron, Kotlin, límites de emisión, recuperación de reclamos irresueltos, fallo real de transporte/commit y política privacidad/DELETE-001. REC/DELTA/BYRON oficiales NOT_RUN; Gate SDD-1 global NO APROBADO. Sin datos reales, DI, cambios Android, migraciones, despliegue ni merge.

Evidencia local C08-01 a C08-05: 86/86 PASS, 10 nuevos escenarios.
- C08-05-Unit.trx: 60/60 PASS; SHA256: 01A99B1BE5EC5ABCBACE75F5E88574E2A83CCEF64205ADFB2E1A04126B9EF6E1
- C08-05-Integration.trx: 26/26 PASS; SHA256: F53DFBD855363D5AF4D04B750DC872BED00E14DC1775E91D5357D3E9687AE6DA


## C08-06 - Frontera experimental de admision y recuperacion

- Verifica firma, binding derivado de datos de autoridad sinteticos y huella del cuerpo real; busca evidencia por digest, comprueba metadatos y reconstruye credencial original antes de reclamar. No acepta metadata de admision del cliente.
- Reutiliza CAS ISSUED a UNRESOLVED. Replays solo devuelven referencia sintetica, con autorizacion actual inyectada y firma valida; nunca reclaman de nuevo. Ausencia, corrupcion, clave revocada o vencimiento de admision no autorizan una nueva ejecucion.
- Ocho nuevos escenarios y correccion xUnit2010 sin imprimir credenciales. No sustituye validacion estricta de DTO, JWT real, autoridad atomica, revocacion concurrente, integracion de negocio ni reconciliacion de commits ambiguos. Sin emisor HTTP ni registro DI. REC/DELTA/BYRON oficiales NOT_RUN; Gate SDD-1 NO APROBADO.

Evidencia local C08-01 a C08-06: 94/94 PASS, 8 nuevos escenarios.
- C08-06-Unit.trx: 60/60 PASS; SHA256: 67727B4CC4062ABF5E0775221CB87A3F9E7496315578BB9462BC88FAAC4F54EB
- C08-06-Integration.trx: 34/34 PASS; SHA256: 47AC37AEB965EA4BCD3C2F4FC3D1B94D97FD520DF78DC46FDD78FB792BD7FB8E
