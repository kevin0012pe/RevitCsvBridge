# Kebimsky

Kebimsky es un complemento para Autodesk Revit. Su comando principal, **Parámetros CSV**, exporta parámetros a CSV, deja editar ese archivo y vuelve a escribir en el modelo después de una vista previa. En la misma pestaña puede exportar, solo para lectura, un CSV largo de parámetros COBie y del prefijo de proyecto que trae compilado el complemento.

También incluye, en la cinta **Kebimsky**:

| Panel | Comando | Dónde se explica |
| --- | --- | --- |
| Intercambio de datos | Parámetros CSV | Esta guía |
| Elementos | Seleccionar elementos | [ELEMENTOS.md](ELEMENTOS.md) |
| Elementos | Cambiar familia / tipo | [ELEMENTOS.md](ELEMENTOS.md) |
| Elementos | Limpiar etiquetas | [ELEMENTOS.md](ELEMENTOS.md#limpiar-etiquetas) |
| Planos | Cambiar membrete | [MEMBRETES.md](MEMBRETES.md) |

No usa Excel ni Office. El trabajo con el modelo ocurre dentro de Revit. Los registros locales quedan en `%LOCALAPPDATA%\Kebimsky\Logs` y no se envían a ningún servicio.

## Requisitos

El instalador publicado es uno solo, para **Revit 2023** y **Revit 2025**, y se instala **solo para el usuario actual** (el nombre del archivo termina en `SingleUser`). Hace falta tener instalada la edición de Revit que se vaya a usar. El MSI no instala Revit.

| Edición en el MSI | Con qué se compiló esa DLL |
| --- | --- |
| Revit 2023 | .NET Framework 4.8 |
| Revit 2025 | .NET 8 |

El proyecto también puede compilarse para Revit 2027.0.1 o posterior (.NET 10, configuración `Release.R27`). Esa edición no va en el MSI publicado.

Cada DLL queda ligada a la API del año con el que se compiló. Esas DLL de Autodesk (`RevitAPI.dll` y `RevitAPIUI.dll`) se leen de la instalación de Revit y no se redistribuyen.

## Instalación

La versión publicada ahora es una preliminar (prerelease), ProductVersion **0.1.32**, compilada desde el commit `8b32ea5` de la rama `feature/vistas-lamina-mover-iconos`:

- Release: <https://github.com/kevin0012pe/RevitCsvBridge/releases/tag/v0.1.0-preview.32>
- Archivo: `Kebimsky-0.1.0-preview.32-Revit2023-2025-SingleUser.msi`
- Última versión publicada: <https://github.com/kevin0012pe/RevitCsvBridge/releases/latest>

1. Cierre Revit 2023 y Revit 2025. Si una sesión sigue abierta, el instalador no puede sustituir las DLL cargadas.
2. Descargue el `.msi` del enlace de arriba.
3. Ábralo con el usuario de Windows que usa Revit. No pide administrador. Copia el complemento en `%APPDATA%\Autodesk\Revit\Addins\2023` y en `%APPDATA%\Autodesk\Revit\Addins\2025`, cada año con su propia DLL.
4. Abra Revit. La pestaña se llama **Kebimsky**.

En Aplicaciones instaladas el producto figura como **Kebimsky Tools para Revit 2023 y 2025**. Una versión posterior del mismo instalador sustituye a la anterior. Una versión más antigua se rechaza.

Esa compilación incluye, además de los comandos de la tabla, **Elementos → Mover elementos**: desplaza la selección una distancia fija en la vista activa (planta, sección o alzado). Ese comando está en el commit del instalador; en `main` todavía no.

El repositorio ya trae el generador del MSI, sin necesidad de otro proyecto de instalador: `installer/Kebimsky.Installer.csproj` (consola .NET 10, WixSharp 2.14.2) y `scripts/BuildMsi.ps1`. El paquete combinado usa alcance por usuario y el sufijo `-Revit2023-2025-SingleUser.msi`. Generarlo exige Windows, el SDK .NET y las DLL de la API de Revit 2023 y 2025. Este repositorio no publica el binario; el archivo que hay que instalar es el del Release.

### Instalación manual, sin MSI

`scripts/BuildPackage.ps1` prepara, en Windows, una carpeta de paquete por año de Revit. Dentro va `Install.ps1`, que copia la DLL a `%APPDATA%\Autodesk\Revit\Addins\<año>\Kebimsky\<versión>` y escribe `Kebimsky.addin` solo para ese usuario. El Release publicado no incluye ese ZIP: la vía de instalación es el MSI.

## Parámetros CSV

Abra un proyecto guardado y editable. En la cinta: **Kebimsky → Intercambio de datos → Parámetros CSV**. La ventana no es modal: puede seguir usando Revit. Las lecturas y escrituras esperan a que Revit esté libre. Hay una ventana por proyecto y se cierra al cerrarlo.

### Exportar

1. En **Exportar**, marque el modelo activo, uno o varios vínculos, o ambos. El modelo activo empieza marcado. Los vínculos descargados no se pueden elegir. **Mostrar vínculos** los oculta y los desmarca.
2. Marque categorías. **Analizar parámetros** carga los parámetros de esos archivos y categorías. Si cambia el origen o las categorías, hay que analizar otra vez.
3. Marque parámetros y pulse **Agregar a columnas**. Puede ordenar columnas y editar el encabezado. Un candado indica solo lectura: se exporta y no se vuelve a escribir. El CSV admite como máximo 256 columnas elegidas.
4. Si hace falta, añada filtros. Un grupo marcado exige todas sus condiciones; desmarcado, cualquiera.
5. **Vista previa…** muestra hasta 1000 filas, con búsqueda y orden. **Exportar CSV…** escribe el archivo.

Por cada modelo se crean dos archivos con el mismo nombre base: el CSV y un acompañante `.revitcsv.json`. Hay que conservarlos juntos. No edite el JSON. Las columnas `__UniqueId`, `__ModelKey` y `__ExportId` son obligatorias.

Los números van con punto decimal, sin separador de miles. Sí/no se escribe `true` o `false`. Una celda vacía en la exportación significa que el elemento no tiene ese parámetro.

### Editar el CSV

Edite solo el CSV con un editor que conserve UTF-8. Puede reordenar filas y columnas, y quitar filas o columnas de parámetros. No cambie las tres columnas técnicas. Si renombra un encabezado en el CSV después de exportar, la importación deja de reconocerlo: vuelva a exportar.

### Volver a importar, con vista previa

1. Abra como modelo activo el mismo proyecto del que salió el CSV. Un vínculo no se modifica desde el anfitrión: hay que abrir su archivo.
2. En **Importar**, pulse **Seleccionar CSV…**.
3. **Validar cambios desde la exportación** empieza activado. Compara el valor que había al exportar con el que hay ahora y bloquea la fila si el modelo cambió entretanto.
4. Pulse **Actualizar vista previa**. La tabla muestra el valor **Actual**, el **Propuesto**, el alcance (instancia o tipo) y los errores. El modelo todavía no cambia.
5. **Aplicar cambios al modelo** solo se habilita si la vista previa no tiene errores. Pide confirmación. Revit puede deshacer toda la importación de una vez.

Una celda vacía, por defecto, conserva el valor. **Vacíos: borrar texto editable** permite vaciar texto; no convierte un vacío en cero. **Aceptar avisos de Revit** incorpora los avisos al informe en lugar de cancelar toda la operación. Los errores de Revit sí cancelan todo.

El proyecto tiene que estar guardado. Mover el archivo o usar Guardar como obliga a exportar de nuevo. Kebimsky no guarda ni sincroniza el RVT.

Los presets de columnas y filtros se guardan en `%LOCALAPPDATA%\Kebimsky\Presets`. No forman parte del instalador y no se borran al desinstalar.

### Exportación en formato largo

En la pestaña **Exportar**, el botón de exportación en formato largo lee el modelo activo y no lo modifica. No usa las columnas ni los filtros de la ida y vuelta, ni los vínculos.

Incluye los parámetros de ejemplar y de tipo cuyo nombre empieza por `COBie` o por el prefijo de proyecto compilado en el complemento. Ese prefijo no se elige en la ventana. **Solo la selección** limita la lectura a lo que esté seleccionado en Revit al pulsar el botón. Antes de escribir, la ventana indica cuántas filas saldrán y pide confirmación.

El CSV usa punto y coma, UTF-8 con BOM, una fila por elemento (o tipo) y parámetro. Al lado se escribe un `.resumen.json` con conteos y la huella del CSV. **Cancelar** no deja ningún archivo. Si el modelo cambia durante la lectura, la exportación se detiene y tampoco escribe.

En el instalador 0.1.32 el texto del botón todavía nombra el prefijo de proyecto. Esta guía no lo repite. El informe `docs/auditoria-publicacion.md` indica qué hay que cambiar en el código y por qué ese MSI hay que regenerarlo antes de hacer público el repositorio.

## Desinstalación

1. Cierre Revit.
2. En Aplicaciones instaladas de Windows, desinstale **Kebimsky Tools para Revit 2023 y 2025**.

Eso quita el manifiesto y las DLL de `%APPDATA%\Autodesk\Revit\Addins\2023` y `\2025`. Los presets, los registros y los CSV que usted haya guardado siguen en su sitio.

Para dejar de cargar el complemento sin desinstalarlo, cierre Revit y cambie la extensión de `Kebimsky.addin` a `Kebimsky.addin.disabled` en cada carpeta `Addins\<año>`.

## Compilar

En Windows, con el SDK .NET y Revit instalado (por defecto `C:\Program Files\Autodesk\Revit <año>`; otra carpeta se indica con `-p:RevitInstallPath`):

```powershell
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R23 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R25 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R27 -p:DeployAddin=false -p:RestoreLockedMode=true
```

El núcleo, sin API de Revit, está en `src/RevitCsvBridge.Core` (`netstandard2.0`). Sus pruebas:

```powershell
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net8.0
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net10.0
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net48
```

Límites del intercambio CSV, definidos en el código: 100 000 filas, 256 columnas elegidas, 64 MiB de CSV y 128 MiB de metadatos.

El estado de las pruebas hechas en cada entrega está en [TESTING.md](TESTING.md). Abrir el complemento dentro de Revit y comprobar instalación y desinstalación del MSI sigue siendo una prueba de Windows que este repositorio no sustituye.

## Licencia

No hay un archivo `LICENSE`. La licencia de Kebimsky está pendiente de decisión de Kevin Mamani. `LICENSE-TEMPLATE.md` es el texto MIT de la plantilla Nice3point (copyright 2021 Nice3point). GitHub lo detecta hoy como licencia del repositorio; no es una elección sobre este complemento.
