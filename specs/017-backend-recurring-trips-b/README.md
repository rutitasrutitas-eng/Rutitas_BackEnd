# Módulo B01 — Primitivas candidatas de planificación

Base de código: ffe93e73381a556ba0ffff48172599fbfd4f51ce.
Referencia contractual: PR #12, SHA 41ce2b8965524085b19c4928f99bd761d90bb5b5,
OpenAPI v0.3 SHA256 31689E1CA9E6E28DE7743B7A86A01A2C4B6F11C5E125F6C7B139F2C81A109DEA.

Alcance: 33 casos unitarios previstos sobre límites, calendario piloto, recurrencia,
intervalos, margen único, disponibilidad y estados candidatos. Reglas puras; no
registro HTTP, base de datos, escrituras, generación de viajes, migraciones ni
transiciones ejecutables. No representa un DTO de API completo. La duración como
intervalo operativo completo, espera mínima cero, horizonte UTC inclusivo y
prioridad de motivos son propuestas, no decisiones ratificadas adicionales.
PREPARED y DISCARDED permanecen candidatos. La validación de intervalos no acredita
serialización; siguen pendientes guardas Mongo, elegibilidad concurrente, unicidad,
fuentes de ubicaciones y duración, privacidad, DTO finales, idempotencia y protocolo
completo de cancelación/reprogramación. No se implementan esos flujos hasta cumplir
las condiciones de DaRa. REC/DELTA/BYRON NOT_RUN; Gate SDD-1 NO APROBADO.
Sin datos reales, cambios a #11/#12, servicios Azure, despliegue ni consumo adicional.
E23/E26/E27 excluidos. Resultados locales pendientes de ejecución.

## Resultado local - 01/12/2026

- Pruebas B01: 33/33 PASS.
- Compilacion Release .NET 10 satisfactoria.
- Module-B01.trx SHA256: 93960A2227ECAD536A5B66584CF1276E2413193F7FA6BD4EB75CB9699B829804
- Primitivas de planificacion aisladas.
- Sin persistencia, endpoints HTTP ni escrituras.
- REC/DELTA/BYRON oficiales: NOT_RUN.
- Gate SDD-1 global: NO APROBADO.
