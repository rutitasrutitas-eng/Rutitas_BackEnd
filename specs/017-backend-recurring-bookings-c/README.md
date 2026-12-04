# Módulo C01 — Modelos y reglas aisladas de reservas

Base ffe93e73381a556ba0ffff48172599fbfd4f51ce. Contrato candidato PR #12,
SHA 41ce2b8965524085b19c4928f99bd761d90bb5b5. Autorización 05 de DaRa.

Modelo interno y planes puros para evaluar reserva y cancelación individual.
No son DTO HTTP completos. El snapshot parcial contiene precio, cantidad,
versión y punto; el snapshot definitivo debe añadir ruta, fecha, vehículo,
conductor y demás campos públicos del contrato. Los datos de entrada son
hechos sintéticos de autoridad, no afirmaciones del cliente.
Las decisiones internas no son todavía códigos Problem públicos. El orden
exacto de errores y exclusión de autorreserva son candidatos a conciliación.
La interfaz atómica es propuesta sin implementación ni registro DI.
No hay consultas HTTP, transacciones reales, índices Mongo, emisión de claves,
replay, cancelación completa, reprogramación ni garantía de recuperación.
El plan de restitución no realiza una escritura ni acredita doble devolución
concurrente; requiere transición condicional y transacción. La ausencia de un
registro no acredita que una operación no ocurrió.

30 casos unitarios previstos. No equivalen a aceptación oficial REC/DELTA/BYRON.
Escrituras funcionales condicionadas a dictamen Mark/Byron; C08 y privacidad
pendientes. Gate SDD-1 NO APROBADO. #11/#12 intactas; E23/E26/E27 excluidas.
Sin datos reales, migraciones, consumo Azure, despliegues ni merge. 0 MXN.

## Resultado local - 01/12/2026

- Pruebas C01: 30/30 PASS.
- Compilacion Release .NET 10 satisfactoria.
- Module-C01.trx SHA256: EEE11A9EACCC344363B2C8951056001C6D0B71AAA6C09E4E332D2AE1A44800E4
- Modelos, reglas puras e interfaces de reservas.
- Sin transacciones funcionales ni escrituras conectadas.
- Activacion condicionada al dictamen Mark/Byron.
- REC/DELTA/BYRON oficiales: NOT_RUN.
- Gate SDD-1 global: NO APROBADO.
