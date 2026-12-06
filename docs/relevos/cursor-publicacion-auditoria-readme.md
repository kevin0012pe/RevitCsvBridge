# Relevo — cursor/publicacion-auditoria-readme-c077

En `main` no estaban `AGENTS.md`, `plantillas/AGENTS-Kebimsky.md` ni `docs/relevos/`. El relevo de pisos está solo en `cursor/pisos-desde-rooms-3b40`. Esta rama no se fusiona a `main` desde aquí.

## Qué hay

- `docs/auditoria-publicacion.md`. El historial no se reescribió.
- README en español, con el MSI ya publicado: <https://github.com/kevin0012pe/RevitCsvBridge/releases/tag/v0.1.0-preview.32> y el archivo `Kebimsky-0.1.0-preview.32-Revit2023-2025-SingleUser.msi`, además de `/releases/latest`.
- `README.md`, `ELEMENTOS.md`, `TESTING.md` y `MEMBRETES.md` ya no nombran el prefijo de cliente ni `src/MembretesHAL`. COBie se mantiene: el código lo busca tal cual.
- El PDF `output/pdf/RevitCsvBridge_Arquitectura_y_Carpetas.pdf` sale de la rama. Sigue en el historial desde `290982b`.
- No hay `LICENSE`. `LICENSE-TEMPLATE.md` es la plantilla MIT de Nice3point; GitHub la toma como licencia del repo. Kevin tiene que decidir.
- No se añadió WiX nuevo ni un workflow. El generador que ya estaba (`installer/Kebimsky.Installer.csproj`, WixSharp 2.14.2, `scripts/BuildMsi.ps1`) se describe tal cual. El MSI publicado es perUser para Revit 2023 y 2025 (`InstallScope.perUser`, sufijo `-Revit2023-2025-SingleUser.msi`, ProductVersion 0.1.32).

## Decisiones

- El código que filtra `CSRT-`, el botón, el JSON de ejemplo y la ordenación de «MEMBRETE HAL…» no se tocan. Cambiarlos obliga a recompilar y a ajustar pruebas. Queda recomendado en la auditoría.
- El MSI publicado sí lleva las cuatro guías con los nombres (carpeta `Documentation` de 2023 y de 2025) y las DLL llevan el prefijo. Hay que regenerarlo desde el commit que se quiera publicar, no desde `main` a secas: `8b32ea5` tiene «Mover elementos» y esta rama no.
- El tag `v0.1.0-preview.32` apunta a `8b32ea5`. Sustituir solo el `.msi` deja el ZIP de código fuente de ese tag.
- La rama de pisos y el PR #1 nombran el hospital. No son ancestros de `main`.

## Verificado aquí

- Núcleo: compilación `Release` de `src/RevitCsvBridge.Core`.
- Pruebas del núcleo: 71/71 en `net8.0` y 71/71 en `net10.0`.
- `net48` no arrancó: el host pide `mono` y en esta máquina no está. Es el mismo proyecto de pruebas.
- `dotnet build` de `Kebimsky.csproj` en `Release.R25` falla aquí, como cabe esperar: no hay `RevitAPI.dll` ni Windows. El error es `CS0246` (`Autodesk` no encontrado), 305 errores.
- El MSI se extrajo con `msiextract` solo para leer propiedades y las guías. No se instaló.
- No hay workflow de GitHub Actions que validar. No se disparó ninguno.

## Cómo seguir

En Windows, con Revit cerrado: instalar el MSI publicado, abrirlo en Revit 2023 y en 2025, exportar, editar el CSV, reimportar con vista previa, probar la exportación larga y desinstalar desde Aplicaciones instaladas. Comprobar que los presets de `%LOCALAPPDATA%\Kebimsky` siguen ahí.

Antes de cambiar la visibilidad del repo: decidir la licencia, regenerar el MSI sin las guías antiguas (y sin el prefijo en las DLL, si también se renombra el código) y no dejar público el tag `v0.1.0-preview.32` ni la rama de pisos mientras conserven los nombres. El historial de `main` solo queda limpio del PDF y de esas guías si se reescribe o si se publica un repositorio nuevo.
