# CONTENT-SAFETY-001 - Concurrencia y memoria

Fecha: 2026-11-27.

Base:
6f78f0b16ea4a7644a8b4d70ed9cef82d3e8f593

Entorno: Windows x64, .NET 10.0.12, SDK 10.0.401.

## Concurrencia

Cinco pruebas nuevas aprobadas.

- Saturacion de dos permisos del decodificador.
- Recuperacion despues de liberar permisos.
- Liberacion ante estructura invalida.
- Rechazo HTTP 503 de la quinta solicitud.
- Liberacion ante excepcion del middleware.

Las pruebas usan saturacion controlada, reflexion
sobre semaforos y ejecucion directa del middleware.
No equivalen a una prueba integral Kestrel.

SHA256 concurrency.trx:
61E6939E0834FF9A4F6B1D61F4D04D306EF122BF5763FFAA23E91721B6CF02A2

## Memoria

Una prueba nueva aprobada.

- Imagen sintetica PNG: 4096 x 4096.
- Entrada comprimida: 75750 bytes.
- Trabajadores concurrentes: 2.
- Decodificaciones completadas: 10.
- Muestras de memoria: 205.
- Tiempo de carga: 3120 ms.
- Recuperacion posterior: PASS.

| Etapa | Private MiB | Working Set MiB | Managed MiB |
|---|---:|---:|---:|
| Baseline | 29.80 | 74.27 | 2.50 |
| After load | 30.04 | 76.80 | 4.85 |
| After idle | 30.04 | 76.81 | 4.86 |
| After GC | 24.47 | 71.30 | 2.44 |
| Pico muestreado durante carga | 287.80 | 333.77 | 4.84 |

Incremento privado maximo observado: 257.99 MiB.
Incremento residual despues de GC: -5.34 MiB.

SHA256 memory.trx:
BE3F2626C21065A893DDB390038F66ED5BF020698CD4283B46D26518F2054FE1

SHA256 memory-report.txt:
01E1F576FD68E8050D9FF599648A86BA17FF031AB16B64FBB4045667B2709CB3

La memoria privada incluye asignaciones administradas
y nativas del proceso de pruebas completo.

Los picos son muestras observadas, no limites absolutos.
No se acredita ausencia general de fugas nativas.
No se establece un presupuesto productivo de memoria.
No se acredita compatibilidad Linux mediante esta prueba.

## Inventario actualizado

- Regresion previa: 208/208.
- Concurrencia adicional: 5/5.
- Memoria adicional: 1/1.
- Casos locales distintos acumulados: 214.
- Casos nuevos Mock acumulados: 176.
- Inventario historico: 200.
- Inventario CI proyectado actualizado: 376.

Los resultados corresponden a ejecuciones separadas.
El inventario proyectado requiere confirmacion mediante CI.

## Infraestructura

Dictamen comunicado ULISES-001:
FAVORABLE CON VERIFICACIONES PENDIENTES.

Los workflows publicos revisados no muestran
despliegue automatico hacia Azure.

Configuraciones privadas, integraciones externas
y capacidad de CI requieren confirmacion previa al push.

## Restricciones

- Push condicionado.
- PR Draft condicionado.
- Merge NO-GO.
- Produccion NO-GO.
- Sin consumo real Azure.
- Sin modificaciones MongoDB Atlas.
- Presupuesto adicional: 0 MXN.
