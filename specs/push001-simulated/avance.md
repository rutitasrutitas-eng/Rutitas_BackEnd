# PUSH-001.3 · Corte Backend del 6 de diciembre

DaRa aceptó QA-003 y QA-005 para el vector P1 en laboratorio. Python 29/29, xUnit 18/18 y JUnit 24/24. La suite autónoma se conserva en xunit/ con sus insumos sintéticos. El transcript, la clave SPKI y la firma DER coinciden byte por byte entre Backend y Android.

| Fixture | SHA-256 |
|---|---|
| transcript.bin | 91638e128d963556b76dc9bfc4757106514d7bb367c084fcc28499fae24ffd83 |
| public.spki.der | 1adcd30e204e5656eec48270187d373368b57115e2e6ba9f2359037ddc14a436 |
| signature.der | c54b9c789cf748c31693fa98547bc3c98fab1ed97df1b3c17c7bc7ab9854743c |

Estimación conservadora del avance experimental Backend por hitos con igual peso: 1 de 8 acreditado (12.5%). Los hitos son vector P1, asociación y recuperación, consumo atómico de proofTicket, idempotencia, concurrencia entre instancias, revocación y aislamiento de cuentas, Outbox con emisor simulado, y seis eventos con destinatarios autorizados. El porcentaje mide hitos acreditados; el esfuerzo restante por hito varía.

La asociación, el ticket, la recuperación de respuesta perdida, la concurrencia y el aislamiento cuentan con contrato y escenarios preparados. Su implementación persistente y las pruebas con dos instancias quedan pendientes. Falta integrar la revocación con los vínculos PUSH y desarrollar el Outbox y el emisor. DEC-PUSH-05 cuenta con un selector de destinatarios y cinco casos unitarios preparados. Aún debe verificarse la ejecución de estos casos y conectar el recordatorio a eventos confirmados.

Siguiente prueba: perder la respuesta después del commit y recuperar bindingId y ETag desde otra instancia sin duplicar la asociación. Solicitamos a DaRa revisión independiente de esa prueba y del aborto previo al commit. Ulises debe dictaminar el perfil P1 y la transición candidata de diez minutos. La aprobación criptográfica del vector tiene alcance local. PR experimental para revisión, presupuesto adicional cero.
