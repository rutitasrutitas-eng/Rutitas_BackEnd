# PUSH-001.3 · Confirmación, recuperación y cambio de cuenta

Estado de los escenarios siguientes: NOT_RUN. Preparación para xUnit y emisor simulado con MongoDB aislado. Usar dos clientes con sesiones sintéticas, dos instancias Backend sobre la misma base, reloj controlado y barreras explícitas para las carreras. Restaurar el estado inicial de cada caso. Comparar el estado persistido desde una conexión independiente tras finalizar cada operación.

## Referencias de QA-003 y QA-005

| Archivo exacto | SHA-256 del archivo |
|---|---|
| Rutitas_P1_xUnit_Mark.zip | 69aa912626e1b2cd7c3bb7aabcc345182e3dcc45a887c97a4ffa2c85a3ba4798 |
| Rutitas_QA_Vector_P1_Candidato.zip | ce37c6426170d77b51740928ca44bca5b3f0421c3d187397d202c961e85bd4f4 |
| Rutitas_PUSH001_Referencia_P1.zip | 952e073d72fc90c4b7ee90d87a78acb5eb712300129b0235a3ef2b1ae7759afe |

El primer ZIP conserva el proyecto, P1Tests.cs, ambos transcripts, el contrato, la clave pública y la firma DER. Corrida P1.trx de Mark en net10.0, Release, aceptada por DaRa: 18/18 PASS_LAB_ONLY. El TRX original queda en la carpeta Resultados de la corrida Windows.

## Casos de integración a ejecutar

| Caso | Preparación y estímulo | Comprobación observable |
|---|---|---|
| 01 · Respuesta de confirm perdida | Confirmar el desafío, cortar la respuesta después del commit y repetir con la misma clave e intención bajo sesión vigente. | Recuperar el mismo ticket vigente. Contar una sola emisión. |
| 02 · Respuesta de PUT perdida | Cortar la respuesta después de persistir el alta. Repetir la petición exacta contra la segunda instancia con ticket consumido y sesión, vínculo y revisión vigentes. | Recuperar el resultado original, incluidos bindingId y ETag. Una mutación y una generación. |
| 03 · Cambio de intención | Repetir la clave idempotente del alta cambiando el cuerpo. | HTTP 409. La asociación, revisión y resultado original siguen intactos. |
| 04 · Límite de expiración | Vencer el desafío o ticket antes de toda confirmación persistida e intentar la mutación. Como control, vencer el ticket después de un PUT confirmado y repetir el caso 02 bajo contexto vigente. | Primera variante: 410 y cero mutaciones. Segunda: solo lectura del resultado persistido. |
| 05 · Consumo concurrente | Liberar a la vez dos PUT idénticos con el mismo ticket hacia instancias distintas. Repetir con una segunda intención para el mismo ticket. | Un único consumo y una mutación. El reintento idéntico converge al resultado persistido. La intención distinta se rechaza. |
| 06 · Interrupción antes de commit | Inyectar un aborto transaccional después de intentar consumir el ticket y antes de confirmar la asociación. Reintentar dentro de vigencia. | Tras abortar: cero asociaciones nuevas, ticket sin consumir y ningún resultado de éxito. Tras confirmar el reintento: un consumo, un resultado y una asociación. |
| 07 · Contexto revocado | Tras el commit, revocar la sesión A. Intentar reproducir el resultado con su JWT y luego con la sesión B. | A recibe 401. B no obtiene el resultado de A. Verificar ausencia de mutaciones y de datos ajenos en la respuesta. |
| 08 · ETag perdido | Recuperar desde la instalación con prueba fresca. Repetir desde otra cuenta que solo conoce UUID y destino. Intentar usar el ticket de recuperación para un PUT. | Solo el propietario autorizado recupera la revisión vigente. El ticket de recuperación sirve exclusivamente para recuperar estado. |
| 09 · Cambio A → B | Simular logout offline de A. Con reloj controlado probar antes y después del límite candidato y, por separado, revocación anticipada. Enviar prueba fresca de B. | B usa la app mientras su registro espera. Cuando sea elegible, el cambio atómico deja un solo vínculo activo, con otro bindingId y generación. El plazo de 10 minutos queda sujeto a ratificación. |
| 10 · Solicitudes y avisos atrasados | Tras activar B, entregar un DELETE, una renovación, un ticket y un trabajo de envío previos de A. En JUnit simular además un aviso de A ya en tránsito. | B conserva vínculo y revisión. El worker suprime el trabajo obsoleto. Android descarta el aviso antiguo antes de presentarlo o navegar. Registrar la evidencia Android por separado. |

Para la corrida futura conservar TRX y, por caso, estado inicial y final, códigos HTTP, número de consumos y mutaciones, revisión y generación mediante etiquetas sintéticas. Excluir JWT, tickets, tokens de entrega y claves privadas de las evidencias.
