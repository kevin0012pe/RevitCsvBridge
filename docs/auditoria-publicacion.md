# Auditoría para hacer público el repositorio

Fecha de la revisión: 6 de diciembre de 2026. El repositorio seguía privado. No se reescribió el historial, no se cambió la visibilidad, no se crearon tags ni Releases y no se subió ningún binario.

Este informe nombra clientes y una organización porque hace falta saber qué hay. Si el repositorio se hace público con este archivo, esos nombres vuelven a estar en `main`. Conviene quitarlo o dejarlo sin los nombres cuando ya se haya decidido qué hacer con el historial.

## Conclusión

**No es seguro hacer público el repositorio ni el Release `v0.1.0-preview.32` tal como están.**

`main`, a partir de este PR, ya no muestra el PDF con la ruta privada ni los nombres de cliente en `README.md`, `ELEMENTOS.md`, `TESTING.md` y `MEMBRETES.md`. Eso no basta:

- El PDF y los nombres siguen en todos los commits anteriores, en el tag `v0.1.0-preview.32` y en el ZIP de código fuente que GitHub genera para ese tag.
- El MSI publicado empaqueta esas cuatro guías con los nombres, y las DLL empaquetan el prefijo y un nombre de familia de membrete.
- La rama `cursor/pisos-desde-rooms-3b40` y el PR #1 nombran un hospital. Ese commit no es ancestro de `main`.

Hacer público solo el árbol nuevo de `main`, sin el historial, los tags antiguos, esa rama y ese MSI, sí es razonable después de decidir la licencia y de sustituir el prefijo en el código si el complemento instalado tampoco debe mostrarlo.

## Alcance y método

- `git rev-list --all`: 13 commits. Ramas: `main` (`8ef58a3`), `feature/vistas-lamina-mover-iconos` (`8b32ea5`, tag `v0.1.0-preview.32`), `cursor/pisos-desde-rooms-3b40` (`52f9c70`). Tags anteriores: `v0.1.0-preview.9`, `v0.1.0-preview.14`.
- `git log -p --all`, `git grep` sobre todos los commits y lectura del PDF (ASCII85 + Flate).
- gitleaks 8.30.0 con `--log-opts=--all`: 13 commits, unos 1,4 MB, **0 hallazgos**.
- El MSI `Kebimsky-0.1.0-preview.32-Revit2023-2025-SingleUser.msi` se descargó solo para listar su contenido. No se ha vuelto a subir.

No hay tokens, claves de API, contraseñas ni correos o teléfonos personales en el contenido de los archivos. Los autores de los commits usan `112518782+kevin0012pe@users.noreply.github.com`, `cursoragent@cursor.com` y `codex@openai.com`. No hay archivos `.rvt`, `.rfa` ni `.rte`. El CSV de la rama de pisos (`configs/Pisos-y-cielos.csv`) es un ejemplo de dos filas (habitaciones 101 y 102), no un volcado de modelo.

## 1. Ruta privada y RIPCON en un PDF — alta

| | |
| --- | --- |
| Commit | Entra en `290982b` («Import RevitCsvBridge project», 30 oct 2026). El mismo blob `6ce06d4d` está en los 13 commits y en el tag `v0.1.0-preview.32`. |
| Archivo | `output/pdf/RevitCsvBridge_Arquitectura_y_Carpetas.pdf` |
| Dónde | Página «Dónde empieza el proyecto». No es una línea de código. |
| Qué es | Ruta de perfil de Windows, nombre de la cuenta y carpeta de OneDrive de la organización RIPCON. Texto enmascarado: `C:\Users\<usuario>\OneDrive - RIPCON\Documentos\<carpetas>\RevitCsvBridge`. El resto del PDF habla de la arquitectura del proyecto. Las otras menciones de `C:\Users\` son el marcador genérico `<usuario>`. |
| En el MSI | No. El instalador no lleva este PDF. |
| Este PR | El archivo se borra de la rama. **Sigue en el historial** y en el código fuente del tag. |
| Qué haría falta | Borrar el archivo en `main` no lo quita del pasado. Para que deje de ser alcanzable hay que reescribir el historial (y los tags) o publicar un repositorio nuevo que no arrastre ese blob. |

## 2. Hospital Antonio Lorena — media

| | |
| --- | --- |
| Commit | Solo `52f9c70`, rama `cursor/pisos-desde-rooms-3b40`. No está en `main` ni en `8b32ea5`. Sigue alcanzable por el PR #1. |
| Archivos | `docs/pisos-y-cielos.md:10` («Revit 2023 es el objetivo (Hospital Antonio Lorena)»). `docs/relevos/cursor-pisos-desde-rooms.md:31` dice «copia del hospital», sin el nombre completo. |
| En el MSI | No. |
| Este PR | No toca esa rama. Un commit nuevo encima no borra `52f9c70`. |
| Qué haría falta | Antes de hacer público el repo, esa rama y el PR no pueden seguir apuntando al commit, o el historial de esa rama hay que reescribirlo. No forma parte de `main`. |

## 3. CSRT, HAL y MembretesHAL — alta en documentación y en el MSI

CSRT, HAL y RIPCON se tratan como cliente u organización. **COBie** se deja en la documentación nueva: es el estándar que el código sí busca (`StartsWith("COBie")`), no un nombre de cliente.

El código no se ha renombrado. La documentación de este PR habla de «prefijo de proyecto» y de COBie, sin el nombre del cliente.

### Documentación, antes de este PR

El texto es el mismo en `main` (`8ef58a3`) y en el commit del Release (`8b32ea5`). Cambian algunos números de línea porque la rama del Release tiene secciones de más.

| Archivo | Líneas en `main` | Líneas en `8b32ea5` y en el MSI | Tipo |
| --- | --- | --- | --- |
| `README.md` | 33, 52, 54, 61, 64 | las mismas | Prefijo de cliente, familias de ejemplo y el botón «Exportar CSRT/COBie…» |
| `ELEMENTOS.md` | 35, 65 | 43, 73 | Familias `CSRT_Habitaciongeneral` / `CSRT_HabitacionStandar` y el nombre del JSON de ejemplo |
| `TESTING.md` | 3, 10, 12, 111 | 28, 35, 37, 136 | El mismo botón, y «el código original de MembretesHAL» |
| `MEMBRETES.md` | 11 | 11 | Ruta `src/MembretesHAL`, que no existe en este repositorio |

Esas cuatro guías, con ese texto, están **dentro del MSI**, dos veces: `Documentation\` de Revit 2023 y `Documentation\` de Revit 2025, bajo `Kebimsky\0.1.0-preview.32\`. Lo copia `scripts/BuildPackage.ps1` y lo empaqueta `installer/Program.cs`. Confirmado al extraer el archivo publicado (ProductVersion 0.1.32, producto «Kebimsky Tools para Revit 2023 y 2025», comentario de instalación para el usuario actual).

**Hay que regenerar el MSI y sustituir el asset del Release antes de hacer público el repo.** Regenerarlo solo con la documentación de este PR no basta: las DLL siguen llevando el prefijo (ver abajo), y este PR no incluye el comando «Mover elementos» del commit `8b32ea5`. Un MSI equivalente al publicado tiene que compilarse otra vez desde ese commit (o desde una rama que lo contenga) después de neutralizar documentación y, si el botón tampoco debe nombrarlo, el código.

El tag `v0.1.0-preview.32` apunta a `8b32ea5`. Aunque se reemplace el `.msi`, GitHub sigue ofreciendo el código fuente de ese tag. El Release que se deje público tiene que salir de un commit ya limpio.

### Código y ejemplos que este PR no cambia

Presentes en `main` y en `8b32ea5`, salvo donde se indica el desplazamiento de líneas. Recomendación: cambiarlos en otro cambio, junto con las pruebas, y no en caliente sobre un instalador ya publicado.

El filtro real está en `src/Kebimsky/Services/RevitLongExportService.cs:24`: el nombre debe empezar por `CSRT-` o por `COBie`. Mientras eso no cambie, la exportación larga sigue siendo la de ese prefijo. Un nombre neutro en el README no cambia el comportamiento.

| Archivo | Líneas en este árbol | Qué es |
| --- | --- | --- |
| `src/Kebimsky/Services/RevitLongExportService.cs` | 13, 24 | Comentario y el filtro del prefijo |
| `src/Kebimsky/ViewModels/RevitCsvBridgeViewModel.cs` | 220, 240, 244, 249, 253, 261, 263, 264, 281, 308, 309 | Textos de estado, título del diálogo y nombre de archivo `CSRT-COBie-…` |
| `src/Kebimsky/Views/RevitCsvBridgeView.xaml` | 293, 294, 295, 386 | Botón «Exportar CSRT/COBie…» y sus textos de ayuda |
| `src/RevitCsvBridge.Core/LongExport.cs` | 406, 407 | Frases del resumen JSON |
| `src/Kebimsky/Views/TypeChangeWindow.xaml.cs` | 28, 29 | Familias de ejemplo del cliente |
| `src/Kebimsky/TitleBlocks/ViewModels/TargetPickerViewModel.cs` | 38 | Ordena primero la familia «MEMBRETE HAL A0-AS BUILT». No es solo un comentario: cambia el orden de la lista |
| `configs/Cambio-CSRT.json` | 8, 9, 11 | Ejemplo con el mismo nombre de familia. El MSI no copia `configs/`; el archivo sí está en git y en el código fuente del tag |
| `tests/RevitCsvBridge.Core.Tests/ElementToolsTests.cs` | 24, 28, 32, 198, 200 | Familias de ejemplo |
| `tests/RevitCsvBridge.Core.Tests/LongExportTests.cs` | 19, 20, 21, 22, 88, 109 | Nombres de parámetro con el prefijo |
| `tools/UiSmoke/Program.cs` | 505, 1016, 1026 | El botón y filas de prueba |
| `tools/ElementToolsUiSmoke/ElementToolsService.cs` | 77, 78, 104, 105, 107, 109, 114 | Familias de ejemplo. En `8b32ea5` esas líneas están en 92, 93, 119, 120, 122, 124 y 129 |
| `tools/ElementToolsUiSmoke/Program.cs` | 66, 71, 80, 100, 102, 104, 106, 109, 113, 115, 121, 317, 327, 339 | Las mismas familias y «MEMBRETE HAL». En `8b32ea5`, «MEMBRETE HAL» está en 378, 388 y 400 |

Dentro del MSI, `Kebimsky.dll` (2023 y 2025) contiene el prefijo en UTF-8 y en UTF-16, el texto del botón y «MEMBRETE HAL». `RevitCsvBridge.Core.dll` contiene el prefijo en los dos mensajes del resumen. RIPCON y Lorena no están en el MSI.

Recomendación, sin aplicarla aquí:

1. Sustituir el literal del filtro por un prefijo que no sea de cliente (constante con un nombre genérico, o un valor que se configure). Actualizar a la vez el botón, los mensajes, el nombre de archivo propuesto, el resumen, las pruebas y el JSON de ejemplo. Renombrar `configs/Cambio-CSRT.json`.
2. Quitar la ordenación especial de «MEMBRETE HAL A0-AS BUILT» y usar nombres de prueba genéricos en la herramienta de humo.
3. Recompilar el MSI desde el commit que se quiera publicar y reemplazar el asset. No reutilizar `v0.1.0-preview.32` como Release público mientras el tag apunte a `8b32ea5`.

Borrar esas cadenas solo en `main` no las quita del historial. Para el código, a diferencia del PDF, el problema inmediato al hacer público el repo es que siguen en HEAD y en el binario. Cambiarlas en un commit nuevo sí limpia el árbol y el próximo MSI. El historial antiguo las conservará igual que cualquier otro cambio.

## 4. Licencia — decisión pendiente

No existe `LICENSE`. No se ha añadido: elegir una licencia le corresponde a Kevin Mamani.

`LICENSE-TEMPLATE.md` es el texto MIT de la plantilla Nice3point, copyright 2021 Nice3point. La API de GitHub informa la licencia del repositorio como MIT a partir de ese archivo (`path: LICENSE-TEMPLATE.md`). No es una decisión sobre Kebimsky. Conviene no dejarlo con un nombre que GitHub interprete como licencia del proyecto hasta que Kevin elija.

## 5. Lo que no apareció

- Secretos, tokens, claves privadas, contraseñas o cadenas de conexión.
- Correos o teléfonos de personas. Los números que parecen un teléfono en las pruebas son conversiones de unidades (por ejemplo el factor de pies a milímetros).
- Rutas `C:\Users\…` en código fuente. Las rutas `C:\Program Files\Autodesk\Revit <año>` y `C:\ruta\…` son la instalación por defecto o un ejemplo.
- Nombres RIPCON o Lorena fuera del PDF y de la rama de pisos.

## Qué hace este PR con todo esto

- Quita el PDF de la rama. Sigue en el historial.
- Reescribe el README y neutraliza `ELEMENTOS.md`, `TESTING.md` y `MEMBRETES.md`. El texto antiguo sigue en el historial, en `8b32ea5` y en el MSI.
- No renombra el prefijo ni las familias en código, pruebas ni `configs/Cambio-CSRT.json`.
- No genera otro MSI ni toca el Release.
