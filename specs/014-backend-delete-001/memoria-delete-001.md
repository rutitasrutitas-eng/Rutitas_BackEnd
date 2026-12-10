# Registro de memoria — BACKEND-DELETE-001

**Corte vigente (2026-12-01):** código integrado en `main` mediante PR #7; verificación local sintética y CI satisfactorias. Aceptación integral y producción NO-GO; 28 escenarios Android–Backend NOT_RUN. El worker está deshabilitado por defecto y su registro se restringe a Testing. El estado efectivo de Azure/Atlas no ha sido comprobado.

## Conciliación 2026-12-01
[PR #7](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/pull/7), head `b1edfca0a27081f17edb01943d9dbeb9d7c00b9b`, merge `071b9484e50fcc227c2f91c346754c711d8c121e` (2026-11-27); [CI #66](https://github.com/rutitasrutitas-eng/Rutitas_BackEnd/actions/runs/45947187300) SUCCESS; 170/170 pruebas locales Release (2 arquitectura, 9 contrato, 95 integración, 26 seguridad, 38 unitarias), según `evidencia-final-correcciones-pr7.md`. No sumar regresiones repetidas.
La autorización inicial del 18/11 fue local; las autorizaciones posteriores permitieron publicación e integración del PR #7. Coordinación autoriza ahora corrección documental, commit, push y PR independiente. El historial anterior se conserva en Git y en los informes fechados. No cambiar contratos, código, infraestructura ni políticas de retención sin autorización.

## DELETE-001 inmediato — decisión de Coordinación del 9 de diciembre de 2026

El borrado confirmado sustituye el periodo de gracia como objetivo funcional.
El contrato candidato v05 delimita el primer alcance en una base local exclusiva:
cuentas sin datos asociados. El modo requiere Testing, una base
rutitas_delete_immediate_test_* en loopback y el worker anterior apagado.
Bloquea las mutaciones ajenas al flujo de cuenta y rechaza el borrado si
la base contiene datos de módulos fuera del alcance. La configuración
existente conserva el comportamiento anterior mientras se completa la
sustitución. Android debe usar el contrato v05 solo contra ese laboratorio.

Pendientes: reconciliar las cuentas previamente programadas, el borrado de
relaciones con terceros y capacidad, el borrado de objetos y su verificación
en Blob, la política de respaldos y la coordinación del contrato con Android.

### Ampliación MongoDB del candidato v05

El borrado transaccional cubre cuentas activas, publicaciones, viajes y
vehículos propios, y reservas propias. Libera las plazas de reservas
confirmadas en viajes ajenos con el CAS existente. Elimina eventos,
guardas y credenciales de recurrencia que estén vinculados al alcance
borrado. Una reserva de un tercero sobre un viaje propio, referencias
remotas ambiguas o colecciones no cubiertas con datos bloquean la
operación completa. Los datos de otros titulares se conservan.

La custodia de documentos y Blob, la disposición de reservas de terceros,
la conciliación de cuentas programadas y el comprobante de un borrado
ante respuesta perdida siguen pendientes. El modo sigue siendo solo de
Testing aislado y queda apagado por defecto.

### DELETE-001 V2 — decisión de Coordinación, 10 de diciembre de 2026

El candidato cierra las relaciones del MongoDB de Testing en una transacción:
elimina las reservas de terceros asociadas a viajes del titular, sus eventos
y comprobantes relacionados. Conserva las cuentas y reservas independientes.
En viajes ajenos devuelve exactamente las plazas confirmadas del titular.
Elimina jobs antiguos vinculados al titular si se borra su cuenta activa.
Las rutas antiguas de recuperación, consulta y cancelación responden 410
en el modo inmediato. Las cuentas que ya quedaron pendientes o en ejecución
requieren una conciliación explícita, con verificación de identidad y sin
reapertura automática.

Las referencias a fotos o documentos en users bloquean el borrado previo a
la confirmación. El lote de fotos feature/profile-photo-blob-mongo contiene
la implementación privada y su cola histórica, pero esta no atribuye todos
los objetos pendientes al titular. Para integrarla se requiere coordinar
el inventario por cuenta, el bloqueo de subidas y la acreditación del
borrado físico con Ulises. No hay un repositorio Backend de documentos de
identidad en el candidato. Conservar este caso pendiente hasta cotejar qué
archivos guarda Android y si algún proveedor conserva copias remotas.
