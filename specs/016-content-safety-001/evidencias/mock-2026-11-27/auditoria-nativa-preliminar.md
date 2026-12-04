# CONTENT-SAFETY-001 - Auditoria nativa preliminar

Fecha: 2026-11-27.

Commit evaluado:
093427d9e16791af1c627f848b78c0088a4daad3

Estado: PARTIAL / MERGE NO-GO.

## Procedencia

SkiaSharp: 4.158.0.

Revision SkiaSharp:
c332e46b6d5e127cc78a03807bd96300c3b6344e

Revision Skia:
b4574ecb9b4292951c64ddce5619628fdaf0451d

Release oficial estable identificado.
17 binarios nativos inventariados previamente.
Manifiesto DEPS recuperado.

No se localizaron archivos candidatos SBOM
en los paquetes NuGet instalados.

## Resultados OSV

11 consultas por commit completadas.
0 errores de consulta.
33 identificadores distintos.
0 avisos marcados como retirados.

| Componente | Avisos OSV |
|---|---:|
| SkiaSharp | 0 |
| Skia | 0 |
| Brotli | 2 |
| Expat | 28 |
| FreeType | 2 |
| HarfBuzz | 0 |
| libjpeg-turbo | 1 |
| libpng | 0 |
| libwebp | 0 |
| Wuffs | 0 |
| zlib | 0 |

Las coincidencias por commit no equivalen a
vulnerabilidades explotables confirmadas.

La inclusion efectiva en los binarios,
las versiones, las correcciones y la
alcanzabilidad requieren revision independiente.

La ausencia de coincidencias tampoco acredita
ausencia de vulnerabilidades.

## Riesgos prioritarios

- Brotli: CVE-2026-111497 y CVE-2026-115946.
- JPEG: OSV-2026-1068, severidad OSS-Fuzz MEDIUM.
- Expat: 28 avisos pendientes de aplicabilidad.
- FreeType: 2 avisos pendientes de aplicabilidad.

No se ha aplicado una correccion a los componentes
nativos de SkiaSharp.

No se autoriza su activacion productiva.

## Revision de exposicion

La busqueda de referencias directas a Brotli
en el codigo funcional devolvio cero resultados.

El contador final del script CS-MOCK-11I mostro
dos por reutilizacion de la variable automatica
Matches de PowerShell.

El resultado correcto de la busqueda es cero.
No se descarta exposicion indirecta.

La rama candidata no introdujo cambios en las
rutas de infraestructura examinadas.

## Actualizacion local .NET

SDK anterior: 10.0.401.
Runtime anterior: 10.0.12.

SDK actualizado y seleccionado: 10.0.404.
Runtime instalado: 10.0.15.
ASP.NET Core instalado: 10.0.15.

Compilacion Release:
- Domain: PASS.
- Application: PASS.
- Infrastructure: PASS.
- Api: PASS.
- Advertencias: 0.
- Errores: 0.
- Duracion: 7.57 segundos.

No se modificaron global.json, Dockerfile,
workflows ni configuraciones productivas.

La actualizacion local no acredita la version
de los runtimes de CI o produccion.

## Pruebas

Casos distintos aprobados acumulados: 214.
Casos nuevos Mock: 176.
Inventario CI proyectado: 376.

Las pruebas historicas fueron ejecutadas antes
de la actualizacion local del SDK.

La compilacion posterior no sustituye
una regresion completa.

La revision CS-MOCK-11M confirmo que V14 ya
tenia cobertura de JWT malformado para texto.

CS-MOCK-11N agrego cinco casos especificos
para firma incorrecta, expiracion y JWT
malformado en imagen.

Los cinco casos fueron aprobados con
.NET 10.0.15. V14 conserva PASS_MOCK.

Inventario acumulado actualizado:
- Casos locales distintos aprobados: 219.
- Casos nuevos Mock: 181.
- Inventario CI proyectado: 381.

Los resultados corresponden a ejecuciones
separadas, no a una regresion conjunta.

## Gobernanza

Revision independiente solicitada a Byron.
Aplicabilidad de avisos: PENDING.

ULISES-001:
FAVORABLE CON VERIFICACIONES PENDIENTES.

La cuenta utilizada para revisar GitHub no
tiene acceso a las opciones administrativas.

Confirmacion solicitada a coordinacion.

Push: CONDITIONAL.
PR Draft: CONDITIONAL.
Merge: NO-GO.
Produccion: NO-GO.
Presupuesto adicional: 0 MXN.

Sin operaciones reales sobre Azure o MongoDB Atlas.

## SHA256 de evidencias originales

- skia-DEPS.txt: F0999E6EF110C59CB58ED338428E31CECDE1EB1F8408D3D3F407ACBA8378C24A
- osv-summary.csv: F5B35D37D1F748FD49D65616E646EC3DF4A9FCB62C6D644A85FB70BB0E16B6F1
- advisory-triage.csv: C019D0A1277D10B95119E659A936D360FABF1962CB8F99472BFA118BDA32CB47
- build-release.txt: 487B259A5133E3CD2165601F5F46599EE230E1AC35CEEC137B58457961E3DDA9
- dotnet-info.txt: 73BB6A07B2C20846537084EC2F7C4CD7F01CA7EE571FE1EE5C3BF32AE951B9B6
