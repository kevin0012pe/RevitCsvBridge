# Kebimsky

## Entrega actual — 0.1.0-preview.23

Herramientas de `Kebimsky.dll`

| Panel | Herramienta | Guía |
| --- | --- | --- |
| Intercambio de datos | Parámetros CSV | Instrucciones más abajo |
| Elementos | Seleccionar elementos por alcance, categoría y filtros | [ELEMENTOS.md](ELEMENTOS.md#seleccionar-elementos) |
| Elementos | Cambiar familia / tipo por categoría, ventana no modal y resultados filtrados | [ELEMENTOS.md](ELEMENTOS.md) |
| Elementos | Limpiar etiquetas con interrogantes o huérfanas mediante reglas por categoría | [ELEMENTOS.md](ELEMENTOS.md#limpiar-etiquetas) |
| Planos | Cambiar membrete conservando casillas de Conjunto y Datos | [MEMBRETES.md](MEMBRETES.md) |

Esta entrega se dirige a **Revit 2023 y 2025**. Cada año usa su propia DLL. El MSI combinado instala ambas ediciones de Kebimsky y también hay instaladores individuales por año. Consulte [TESTING.md](TESTING.md) para el estado de compilación, pruebas e instalación. La validación funcional de la ventana no modal y del cambio de etiquetas sobre un modelo real sigue pendiente. Se conservan las configuraciones de 2027 en el proyecto, pero esta ampliación no se valida para ese año.

**Cambiar familia / tipo** permite elegir una categoría por regla, tomar origen y destino desde elementos del modelo, localizar resultados y filtrar por checks, texto o estado. Incluye cotas permanentes, cotas de elevación, notas de texto, estilos de líneas de detalle, regiones de relleno y tipos de ventanas gráficas. La ventana permanece abierta mientras se navega por Revit y conserva el conjunto revisado. Si se modifica el modelo, exige actualizar antes de aplicar. Los archivos de configuración antiguos se importan y las nuevas exportaciones incluyen la categoría.

**Limpiar etiquetas** permite combinar reglas para puertas, barandas, habitaciones y demás categorías de etiquetas de Revit en la vista activa. La vista previa permite localizar cada etiqueta y revisar los motivos antes de confirmar el borrado. Las reglas se pueden compartir mediante JSON. [Ejemplo de limpieza](configs/Limpieza-Etiquetas.json)

El código incluye el núcleo independiente de Revit, las ventanas WPF, las pruebas, los ejemplos de configuración y los scripts de compilación, instalación y generación de MSI. Las DLL generadas, instaladores e informes locales se excluyen del control de versiones.

Para verificar las ventanas nuevas y el respaldo de membretes sin abrir Revit:

```powershell
dotnet run --project tools/ElementToolsUiSmoke/ElementToolsUiSmoke.csproj -c Release -- artifacts/element-tools-ui
```

Esta comprobación usa las ventanas reales con datos simulados y no modifica modelos. Las instrucciones de compilación para cada año y la generación de MSI se encuentran más abajo. Las secciones de entregas anteriores describen su propio estado histórico.

La herramienta **Kebimsky → Planos → Cambiar membrete** conserva las casillas Sí/No de Conjunto y Datos al cambiar la familia/tipo de un membrete. Consulte [MEMBRETES.md](MEMBRETES.md).

La guía del panel **Elementos** describe la selección, el cambio de tipo y la limpieza de etiquetas. [Guía de Elementos](ELEMENTOS.md) · [Ejemplo CSRT](configs/Cambio-CSRT.json)

Complemento con configuraciones para **Revit 2023, 2025 y 2027**, generado con **Nice3point.Revit.Templates 6.3.2**. Su primera herramienta, **Parámetros CSV**, exporta parámetros a CSV UTF-8, permite revisar cambios antes de importarlos y guarda configuraciones reutilizables en JSON. Kebimsky es el nombre de la colección para incorporar otras utilidades de Revit. No utiliza Excel, Office ni automatización de hojas de cálculo.

Kebimsky `0.1.0-preview.9` se compiló y empaquetó para Revit 2025. Se instaló manualmente para el usuario actual; su ejecución dentro de Revit sigue pendiente. Las entregas `RevitCsvBridge` citadas más abajo son anteriores al cambio de nombre.

## Uso

1. Abra un proyecto RVT guardado y editable. En la cinta, abra **Kebimsky → Intercambio de datos → Parámetros CSV**. La ventana es flotante (no modal): Revit sigue disponible mientras está abierta. Las lecturas y escrituras del modelo se envían a Revit y se ejecutan cuando Revit está libre; mientras tanto la ventana muestra «Revit está procesando…» y desactiva sus controles. Si termina un comando de Revit en curso, la solicitud continúa. Se abre una sola ventana por sesión, ligada al proyecto desde el que se abrió, y se cierra al cerrar ese proyecto. Los presets ocupan una sola fila. Las secciones se redimensionan arrastrando los divisores entre ellas, y **Tamaño** (arriba a la derecha, o Ctrl + rueda del ratón) amplía texto y controles entre 90 % y 160 %. El tamaño de la ventana, los divisores y el tamaño del texto se guardan para el usuario en `%LOCALAPPDATA%\Kebimsky\Layouts\parametros-csv.txt`.
2. En **Exportar → Origen de datos**, marque el modelo activo, uno o varios vínculos, o ambos. El modelo activo está marcado inicialmente. **Mostrar vínculos** oculta los vínculos y los desmarca para no exportarlos por error. **Todos**, **Ninguno** y **Actualizar** actúan sobre los archivos visibles; los vínculos descargados aparecen deshabilitados. En **Categorías**, use el buscador (no distingue mayúsculas ni tildes), **Solo de modelo** (activado por defecto; oculta categorías de anotación, analíticas e internas como `<Boceto>`) y **Ver solo marcadas** (al desmarcar una categoría con este filtro activo, se oculta). Revit nombra igual algunas categorías distintas; la lista las distingue, por ejemplo «Vistas — vistas del proyecto» (`OST_Views`) y «Vistas — marcas de sección, alzado y llamada» (`OST_Viewers`). **Todas** y **Ninguna** solo afectan a las categorías visibles, y una categoría marcada nunca se oculta por el filtro de modelo. Pulse **Analizar parámetros**. Cambiar los orígenes o las categorías invalida el análisis; volver a analizar conserva las columnas (con sus encabezados) y los filtros que siguen disponibles, e indica en la barra de estado lo que se quitó.
3. Busque parámetros, marque los que necesita y pulse **Agregar a columnas**. En Categorías, **Solo planificables** (activo al inicio) deja solo las categorías que Revit admite en tablas de planificación, además de planos y vistas; las marcadas siempre se muestran. Junto a cada parámetro se indica en cuántas de las categorías analizadas existe (por ejemplo «2/3 categorías») y el detalle por elementos aparece al pasar el ratón. Un candado señala los parámetros de solo lectura (se exportan, pero no se importan); el candado claro indica que solo algunos elementos lo bloquean. El candado no detecta elementos tomados por otro usuario ni restricciones de grupos. **Ver solo marcados**, **Solo comunes a todas**, **Ocultar solo lectura**, **Marcar visibles** y **Ninguno** actúan sobre la lista; «ya es columna» marca los parámetros ya agregados. El CSV admite 256 columnas como máximo. En la vista previa, «— no aplica —» señala los elementos que no tienen el parámetro; en el CSV esa celda queda vacía. Edite los encabezados y use Subir/Bajar para ordenarlos; con Mayús o Ctrl puede seleccionar varias columnas y subirlas, bajarlas o quitarlas juntas. **Eliminar**, junto a la lista de presets, borra de la PC el preset elegido tras pedir confirmación, sin cambiar la configuración que tiene en la ventana. Cada parámetro indica su alcance Instancia/Tipo. Las unidades aparecen en el nombre cuando corresponden. Si varios parámetros tienen el mismo nombre y alcance, se distinguen por tipo de dato (por ejemplo «Categoría [Instancia] — texto»), después por archivo de origen y, por último, por su origen e identificador técnico. Los parámetros que guardan una referencia por ID (nivel, categoría, fase…) se exportan como número y no se pueden importar; están ocultos salvo que marque **Ver parámetros de ID**.
4. Añada condiciones y grupos. Un grupo marcado exige todas sus condiciones (**Y**); desmarcado exige cualquiera (**O**). Se admiten grupos anidados. El grupo principal vacío equivale a no aplicar filtros adicionales. Un grupo anidado vacío es un error.
5. Pulse **Vista previa…** para abrir una ventana redimensionable con una muestra de hasta 1000 filas. Identifica el archivo de origen de cada fila, permite ordenar las columnas y buscar texto en todas ellas, y oculta por defecto las columnas técnicas `__UniqueId`, `__ModelKey` y `__ExportId` (siempre se incluyen en el CSV). Desde esa ventana puede actualizar la muestra o exportar. Se crea un par `datos.csv` y `datos.revitcsv.json` por RVT. Si selecciona varios, elija carpeta y nombre base: se añadirán un número y el título del modelo a cada nombre. Mantenga cada CSV junto a su JSON, con el mismo nombre base. Todos los datos se validan antes de guardar; si falla la escritura de un lote, el mensaje indica cuántos pares se guardaron.
6. Edite **solo el CSV** con un editor de texto que preserve UTF-8. Use punto decimal, sin separadores de miles, y `true`/`false` para sí/no. La herramienta escapa comas, comillas y saltos de línea. Puede ordenar filas/columnas y omitir filas o columnas de parámetros.
7. Abra como modelo activo el RVT del que procede el CSV. En **Importar**, seleccione el CSV y elija si desea **Validar cambios desde la exportación** (activado por defecto). Pulse **Actualizar vista previa** y revise valores actuales/propuestos, alcance de tipo y errores. Cambiar el interruptor invalida la vista previa anterior. **Aplicar cambios** requiere una vista previa sin errores y una confirmación. Para modificar un vínculo, abra su RVT de origen; no se escribe dentro de un vínculo desde el anfitrión.
8. Guarde el informe cuando necesite conservar el resultado. Revit permite deshacer la importación como una sola operación.

Las columnas `__UniqueId`, `__ModelKey` y `__ExportId` son obligatorias y no se editan. Las columnas elegidas se vinculan a parámetros por el encabezado registrado en el JSON y su identidad técnica; no se busca ciegamente el primer parámetro con el mismo nombre. Los encabezados elegidos pueden configurarse antes de exportar; renombrarlos después en el CSV requiere una nueva exportación.

## Exportación CSRT/COBie en formato largo

**Exportar CSRT/COBie…** (pestaña Exportar) vuelca todos los parámetros cuyo nombre empieza por `CSRT-` o `COBie` (sin distinguir mayúsculas), de ejemplares y de sus tipos, con una fila por elemento-o-tipo y parámetro. Solo lee: no abre transacciones, no aplica reglas de llenado y no filtra por catálogo, categoría ni fase. No usa las columnas ni los filtros de la pestaña, y es independiente de la exportación/importación de ida y vuelta. Solo exporta el modelo activo, no los vínculos.

- Alcance: todo el modelo o, con **Solo la selección**, los elementos seleccionados en Revit al pulsar el botón. Antes de escribir muestra el número exacto de filas y pide confirmación.
- Archivo: UTF-8 con BOM, separador `;` fijo, comillas RFC 4180, números con punto decimal y cultura invariante, filas ordenadas por `UniqueId` y luego por `Parametro`. No lo guarde desde Excel si otro proceso va a leerlo.
- Columnas: `UniqueId`, `ElementId`, `EsTipo`, `TipoUniqueId`, `TipoElementId`, `CategoriaId`, `CategoriaNombre`, `Familia`, `NombreTipo`, `FaseCreacionId`, `FaseCreacionNombre`, `FaseDemolicionNombre`, `GrupoId`, `Workset`, `PropietarioActual`, `EditablePorMi`, `ModeloArchivo`, `Seleccionado`, `EjemplaresDelTipo`, `Parametro`, `ParametroClave`, `ParametroGUID`, `EsCompartido`, `Origen`, `StorageType`, `TipoDato`, `EsSiNo`, `SoloLectura`, `VariaEnGrupos`, `TieneValor`, `ValorCrudo`, `ValorMostrado`, `UnidadProyecto`, `ValorEnUnidadProyecto`.
- `TieneValor=false` siempre lleva `ValorCrudo` vacío; un 0 real lleva `TieneValor=true`. El texto se exporta tal cual, aunque sean solo espacios. `ValorCrudo` de los decimales está en unidades internas de Revit; `ValorEnUnidadProyecto` y `UnidadProyecto` lo acompañan cuando la magnitud tiene unidad. `ValorMostrado` depende del idioma de Revit y es solo referencia.
- `ParametroClave` es `shared:<GUID>` o `id:<id de la definición en este modelo>`; junto con `UniqueId` y `Origen` identifica la fila. Las filas de tipo dejan vacíos fase, grupo y demolición, y llevan `EjemplaresDelTipo` (ejemplares de ese tipo en todo el modelo).
- Un ejemplar cuyos parámetros CSRT/COBie están todos en su tipo lleva una sola fila con `Parametro` vacío y `ParametroClave` = `(sin parametros de ejemplar)`, para conservar su fase, categoría, grupo y selección.
- `PropietarioActual` y `EditablePorMi` proceden de la copia local del modelo compartido; sincronice antes si necesita que estén al día.
- Junto al CSV se escribe `<nombre>.resumen.json` con la versión de Revit y de Kebimsky, fecha, `ExportId`, alcance, conteos (elementos revisados, ejemplares, tipos, filas, filas sin valor, solo lectura, por `StorageType`), huella SHA-256 del CSV, comprobaciones y advertencias. La fecha y el `ExportId` no están en el CSV: dos exportaciones sin cambios en el modelo dan la misma huella.
- El resumen incluye `VinculosDeParametros`: por cada parámetro de proyecto o compartido `CSRT-*`/`COBie*`, su `ParametroClave` (la misma del CSV), GUID, si es de ejemplar o de tipo (`Ambito`), `TipoDato`, `VariaEnGrupos` y las categorías a las que está vinculado (`Id` y `Nombre`). Sirve para distinguir «el parámetro no existe en esta categoría» de «existe y está vacío» sin deducirlo por ausencia de filas. `ParametrosSinVinculoDeProyecto` lista los parámetros que tienen filas en el CSV pero no son vínculos de proyecto (vienen de la familia o son integrados).
- La exportación avanza por tramos cortos: la barra inferior muestra la etapa, el porcentaje y las filas escritas, y **Cancelar** la detiene sin escribir ningún archivo. El resto de la ventana queda deshabilitado mientras tanto. Entre tramos Revit sigue respondiendo; si el modelo cambia, se cierra o deja de ser el activo durante la lectura, la exportación se detiene con un mensaje y no se escribe ningún archivo. El CSV se escribe en un temporal y solo sustituye al anterior cuando ha pasado las comprobaciones.
- Al terminar se relee el archivo y se comprueba: número de filas, número de campos, orden, claves sin repetir y que ninguna fila sin valor tenga `ValorCrudo`. Si una comprobación falla no se sustituye el archivo anterior.

## Presets

La selección de archivos de origen pertenece a la ventana actual y no se guarda en el preset. Seleccione los orígenes antes de cargar un preset. Las categorías y los parámetros disponibles se obtienen de esos archivos.

Un preset conserva categorías, filtros y grupos Y/O, columnas ordenadas, identidades de parámetros, unidades, separador y política de celdas vacías. **Guardar preset** lo almacena localmente. **Exportar preset** crea un JSON compartible. **Importar preset** crea una copia local y nunca sobrescribe otro preset por coincidencia de nombre. **Nuevo** crea una configuración vacía conservando las categorías actuales. Para duplicar una configuración, expórtela e impórtela como copia.

Los presets se guardan en `%LOCALAPPDATA%\Kebimsky\Presets`. Al abrir la herramienta por primera vez se copian los presets de `%LOCALAPPDATA%\RevitCsvBridge\Presets` que no existan en la carpeta nueva; si la copia se interrumpe, se reintenta en la siguiente apertura. Los archivos anteriores permanecen en su lugar. El formato actual es versión 1. Se rechazan versiones futuras desconocidas y archivos malformados. Los parámetros compartidos se identifican por GUID; los incorporados por identificador de API. Los parámetros locales de proyecto/familia pueden necesitar una correspondencia al cambiar de modelo. Solo se propone una correspondencia única por nombre, ámbito, tipo de dato y unidad, y se solicita revisión antes de aceptarla. No se crean parámetros automáticamente.

El archivo acompañante de cada CSV conserva la extensión `.revitcsv.json`; el cambio de marca no altera el formato de los archivos ya exportados.

## Comportamiento de importación

- Por defecto, una celda vacía conserva el valor. La opción **Vacíos: borrar texto editable** permite vaciar texto; no convierte vacíos en cero ni borra parámetros numéricos.
- Un parámetro inexistente es diferente de uno vacío. No satisface automáticamente un filtro «Distinto de».
- La misma identidad de tipo solo se escribe una vez. Dos filas con valores contradictorios, incluso una fila conservada frente a otra editada, bloquean toda la operación. Si solo desea modificar un tipo una vez, puede conservar una sola de sus filas en el CSV, revisando el impacto sobre las demás instancias.
- El interruptor **Validar cambios desde la exportación** empieza activado cada vez que se abre la ventana. Activado, compara los valores originales con los actuales y bloquea si cambiaron. Desactivado, los valores del CSV para parámetros editables pueden reemplazar los valores actuales, incluso si coinciden con la exportación antigua. La columna **Actual** muestra el valor de Revit en el momento de generar la vista previa. Si el valor propuesto ya coincide con el actual, no se escribe. Un vacío con la opción de borrar desmarcada conserva el valor actual.
- El interruptor solo afecta a la comparación con los valores antiguos. Siempre se validan el modelo, los identificadores de exportación, la definición del parámetro, su tipo/propietario y si admite escritura. Las columnas de solo lectura sin editar se conservan. Los cambios posteriores a la vista previa también bloquean la aplicación; vuelva a generar y revisar la vista previa.
- Los números se intercambian en la unidad registrada por columna. El CSV muestra hasta 12 cifras significativas para ocultar el ruido de conversión de unidades (`3000` en lugar de `3000.0000000000005`); el JSON acompañante conserva el valor interno exacto. Una celda sin editar nunca se escribe, y un valor editado se escribe con la precisión indicada. Las exportaciones anteriores, con 17 cifras, siguen siendo válidas. Cambiar las unidades de presentación del proyecto después de exportar no cambia la unidad del archivo.
- La tolerancia de filtros numéricos es absoluta y está expresada en la unidad indicada. Su valor inicial es `1e-9`; puede elegir `0` para igualdad exacta. Esta tolerancia es independiente del interruptor de validación de importación.
- Se valida antes de escribir, tras regenerar y tras confirmar la transacción. Un grupo de transacción permite revertir si un actualizador altera el resultado. Los errores de Revit siempre cancelan toda la importación con su descripción. Por defecto, las advertencias nuevas también la cancelan. Si marca **Aceptar avisos de Revit** antes de aplicar, las advertencias (por ejemplo, Marcas duplicadas) se aceptan y se listan con sus ID en el informe de importación; nunca se descartan silenciosamente ni se resuelven eliminando elementos. Esta opción solo afecta a la aplicación y no invalida la vista previa.

## Alcance y límites de esta versión

- Exporta el modelo activo y los vínculos RVT directos seleccionados. Las colocaciones repetidas de un mismo modelo no duplican sus elementos. Los vínculos anidados, descargados y los documentos de familia no se recorren. Exporta instancias y sus parámetros de tipo; no incluye tipos sin instancias ni transforma coordenadas por colocación.
- Los modelos se exportan por separado, conservando sus identidades y unidades. La importación permanece limitada al RVT de origen abierto como modelo activo. No se modifican, guardan ni cierran documentos vinculados.
- Un parámetro ausente en una fuente deja una columna vacía; no se buscan equivalencias por nombre entre modelos. Cuando un mismo nombre identifica parámetros diferentes, la lista los distingue por origen. Si las unidades de un filtro no coinciden entre fuentes, se solicita exportarlas con filtros propios o unificar las unidades. Cada JSON registra las unidades de las columnas de su modelo.
- Al seleccionar varios modelos se ofrecen las categorías integradas de Revit, cuyas identidades son comunes entre archivos. Para categorías locales o de importaciones, seleccione un solo modelo. Si las unidades de una columna varían entre fuentes, la vista previa muestra **Unidades del archivo** junto al origen.
- Texto, números, enteros de parámetros de proyecto/familia/compartidos y sí/no admiten importación si Revit permite escribirlos. Identificadores, referencias `ElementId`, parámetros de solo lectura y enteros incorporados que pueden representar enumeraciones son de exportación únicamente.
- Solo importa CSV producidos por la herramienta con su JSON acompañante. No incluye asignación manual de CSV externos ni edición de metadatos.
- Los archivos sin guardar no se admiten. La procedencia usa la información del proyecto y su ubicación guardada/central o identidad cloud. Mover o usar Guardar como requiere reexportar. Una copia del mismo modelo sustituida en la misma ubicación no siempre puede distinguirse de su original.
- No guarda ni sincroniza automáticamente el RVT. Restricciones de fórmulas, grupos, propiedad y colaboración se validan por Revit y pueden impedir una escritura.
- El trabajo con el modelo se ejecuta en el hilo de Revit mediante un ExternalEvent: la ventana no bloquea Revit, pero Revit sí queda ocupado mientras analiza o exporta. Acote categorías en modelos grandes. Límites: 100 000 filas, 256 columnas elegidas, 2 millones de celdas CSV, 64 MiB de CSV, 128 MiB de metadatos, 4 MiB por preset y 8 niveles/256 nodos de filtros.
- **La prueba funcional dentro de Revit con un modelo real está pendiente.** El empaquetado ejecuta las pruebas automatizadas del núcleo y de interfaz para la plataforma de destino. El informe `.msi.validation.json` junto al instalador registra la verificación de su contenido. Use una copia del modelo para las pruebas de integración.

## Compilar y probar

Requiere SDK .NET 10 para desarrollo y las DLL de la API de cada Revit de destino. Visual Studio 2026 puede abrir `src/Kebimsky/Kebimsky.csproj` y seleccionar la configuración correspondiente.

| Revit | Configuraciones | Plataforma de destino | Dependencias fijadas |
| --- | --- | --- | --- |
| 2023 | `Debug.R23` / `Release.R23` | .NET Framework 4.8 | `packages.lock.json` |
| 2025 | `Debug.R25` / `Release.R25` | .NET 8 Windows | `packages.R25.lock.json` |
| 2027.0.1 o posterior | `Debug.R27` / `Release.R27` | .NET 10 Windows | `packages.R27.lock.json` |

Cada DLL queda vinculada a la versión de la API usada al compilarla. Use las referencias de la edición más antigua que quiera admitir. R25 se dirige a .NET 8 y utiliza Toolkit 2025.0.1, que referencia la API 25.0.0.0. Las referencias de 2025.0 permiten cubrir las actualizaciones posteriores, pendiente de validación en Revit. R27 utiliza Toolkit 2027.0.0, cuya API mínima es 27.0.10.0, correspondiente a **Revit 2027.0.1**.

Para R25, utilice las referencias de Revit 2025.0–2025.4 basadas en .NET 8. Revit 2025.5 ejecuta .NET 10 y requiere una prueba funcional adicional de la misma DLL. Si el equipo de desarrollo solo tiene 2025.5, indique una carpeta con las referencias de la API 2025 anteriores mediante `-p:RevitInstallPath="C:\ruta\API2025"`. Para empaquetar con esas referencias, `BuildPackage.ps1` acepta `-RevitInstallPath "C:\ruta\API2025"`.

Los siguientes comandos permiten compilar y comprobar las configuraciones indicadas. Consulte `TESTING.md` para conocer lo ejecutado.

```powershell
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R23 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R25 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R27 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net48
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net8.0
dotnet run --project tests/RevitCsvBridge.Core.Tests/RevitCsvBridge.Core.Tests.csproj -c Release -f net10.0
dotnet run --project tools/UiSmoke/UiSmoke.csproj -c Release -- artifacts/ui-check
# Ejemplos de empaquetado; use una versión nueva si la entrega ya existe:
& .\scripts\BuildPackage.ps1 -Version 0.1.0-preview.9 -MsiVersion 0.1.9 -RevitVersion 2025
& .\scripts\BuildPackage.ps1 -Version 0.1.0-preview.9 -MsiVersion 0.1.9 -RevitVersion 2027
```

La compilación utiliza directamente las DLL de la instalación indicada en `RevitInstallPath` (por defecto `C:\Program Files\Autodesk\Revit <año>` según la configuración). Las DLL de Autodesk no se distribuyen. La compilación no despliega por defecto. Las dependencias están fijadas en el proyecto y el archivo de bloqueo NuGet. La auditoría de vulnerabilidades NuGet no se pudo comprobar durante la generación de preview.9.

La prueba de interfaz enlaza los mismos ViewModels y XAML, usa un modelo simulado y no llama a la API de Revit. El parámetro `-p:RevitVersion=2025` o `2027` selecciona su plataforma .NET, y el valor predeterminado es 2023. Sus imágenes son ejemplos de interfaz con datos ficticios.

El empaquetado también compila el generador de MSI de `installer`, basado en WixSharp y en el instalador de **Nice3point Revit AddIn Solution 6.3.2**. Las dependencias del generador tienen su propio `packages.lock.json`. No se necesita instalar WiX globalmente. El equipo que genera el MSI necesita el SDK .NET 10; el destinatario recibe un MSI con interfaz nativa y no necesita el SDK ni PowerShell.

`Version` identifica la entrega y la carpeta de DLL. `MsiVersion` es la versión numérica de Windows Installer: tres partes, hasta `255.255.65535`. Para las versiones preview se exige indicarla explícitamente. Aumente siempre `MsiVersion` en cada entrega, también al pasar de preview a estable; Windows Installer no compara el sufijo `preview`. Por ejemplo, después de `0.1.7` use `0.1.8` o una versión superior. Cada año de Revit tiene un UpgradeCode estable e independiente, de modo que las entregas actualizan únicamente ese destino.

Para generar únicamente el MSI de un paquete Kebimsky previamente preparado, por ejemplo:

```powershell
& .\scripts\BuildMsi.ps1 -PackageRoot .\artifacts\packages\Kebimsky-0.1.0-preview.9-Revit2025 -MsiVersion 0.1.9
```

Los archivos se guardan en `artifacts/installers`, con un inventario JSON que registra versión, alcance y SHA-256. Las entregas existentes no se sobrescriben. `BuildMsi.ps1` valida las tablas del MSI, extrae su cabina sin instalarlo y compara las huellas de todas las DLL embebidas y la ruta del manifiesto. El resultado queda en `<archivo>.msi.validation.json`; los archivos de inspección permanecen en `artifacts/msi-verification`.

## Instalación y estructura

La entrega Kebimsky `0.1.0-preview.9` para Revit 2025 incluye el MSI `artifacts/installers/Kebimsky-0.1.0-preview.9-Revit2025-SingleUser.msi` y el ZIP `artifacts/packages/Kebimsky-0.1.0-preview.9-Revit2025.zip`. El paquete contiene la DLL y sus dependencias en `payload`. Las entregas históricas `RevitCsvBridge` `0.1.0-preview.8` se generaron para Revit 2025 y 2027.0.1 o posterior. Consulte `TESTING.md` para el estado de las comprobaciones.

Los scripts admiten 2023, 2025 y 2027. `BuildPackage.ps1 -RevitVersion <año>` genera un paquete para cada año, con 2023 como valor predeterminado. Las entregas se llaman `Kebimsky-<versión>` y, para 2025 y 2027, incluyen `-Revit2025` o `-Revit2027` antes de `.zip` o `-SingleUser.msi`. El MSI y `Install.ps1` toman el año de `package.json` y registran el complemento en `%APPDATA%\Autodesk\Revit\Addins\<año>`. Los paquetes incluyen `Kebimsky.dll`, `Kebimsky.addin` y, para 2025/2027, `Kebimsky.deps.json`.

### MSI combinado para Revit 2023 y 2025

Abra `Kebimsky-0.1.0-preview.23-Revit2023-2025-SingleUser.msi` con ambas sesiones de Revit cerradas. Una sola instalación por usuario registra el complemento en `%APPDATA%\Autodesk\Revit\Addins\2023` y `%APPDATA%\Autodesk\Revit\Addins\2025`, con las dependencias de cada año.

El MSI combinado actualiza los MSI individuales de Kebimsky de ambos años hasta su versión numérica. Si está registrada la suite anterior que incluye **Ocultar niveles vinculados**, Windows Installer impide que los dos paquetes administren los mismos manifiestos. Use el MSI combinado para futuras actualizaciones de esta instalación.

Para generarlo desde los dos paquetes de la misma entrega:

```powershell
& .\scripts\BuildMsi.ps1 -PackageRoot .\artifacts\packages\Kebimsky-0.1.0-preview.23 `
    -Revit2025PackageRoot .\artifacts\packages\Kebimsky-0.1.0-preview.23-Revit2025 -MsiVersion 0.1.23
```

### MSI para el usuario actual

La entrega histórica `RevitCsvBridge` para 2023 incluye `artifacts/installers/RevitCsvBridge-0.1.0-preview.7-SingleUser.msi`. Guarde su trabajo y cierre Revit; después abra el MSI con doble clic desde su sesión normal de Windows. Instala solo para ese usuario, con privilegios limitados, en `%APPDATA%\Autodesk\Revit\Addins\2023`. Las DLL de esa entrega se guardan en `RevitCsvBridge\<Version>` y el manifiesto raíz apunta a esa carpeta mediante una ruta relativa.

El MSI registra el producto en **Aplicaciones instaladas** de Windows. Una entrega con `MsiVersion` superior actualiza la anterior; una inferior se rechaza. Para reparar o desinstalar, use esa misma entrada de Windows y cierre Revit antes, ya que sus DLL pueden seguir cargadas. El instalador desactiva el cierre automático de aplicaciones y el reinicio automático del equipo. Las actualizaciones y la desinstalación conservan los presets, los registros y los CSV/JSON del usuario.

La instalación por usuario evita solicitar elevación por diseño. Una política corporativa puede bloquear instalaciones MSI por usuario. La versión de Revit de destino y sus prerrequisitos deben estar instalados previamente.

El MSI de Kebimsky está diseñado para actualizar el MSI anterior de `RevitCsvBridge` del mismo año de Revit porque conserva su identificador de actualización. Si instaló la versión anterior manualmente, desactive `RevitCsvBridge.addin` antes de instalar el MSI de Kebimsky para evitar dos registros. El nuevo `Install.ps1` hace ese respaldo automáticamente cuando reconoce el identificador del complemento anterior.

### Paquete ZIP e instalación manual

El instalador PowerShell sigue disponible. Puede copiar una versión nueva a una carpeta independiente mientras Revit está abierto; las sesiones abiertas siguen usando la versión que cargaron. Para utilizar las funciones nuevas, guarde su trabajo y cierre y vuelva a abrir las sesiones de Revit. Este comportamiento del script no garantiza que un MSI pueda retirar DLL antiguas mientras estén cargadas.

El paquete `artifacts/packages/Kebimsky-0.1.0-preview.9-Revit2025` incluye `Install.ps1`; también se generó un ZIP junto a esa carpeta. Ejecute el instalador en PowerShell; instala solo para el usuario actual. Si Revit ya está abierto, reinícielo después de guardar su trabajo para cargar el complemento. La instalación verifica las huellas SHA-256 de los archivos del paquete y de sus copias instaladas, conserva un respaldo de un manifiesto anterior de esta misma herramienta y usa una carpeta distinta por versión dentro de `%APPDATA%\Autodesk\Revit\Addins\2025\Kebimsky`. El manifiesto registra una ruta relativa a esa carpeta.

```powershell
& .\artifacts\packages\Kebimsky-0.1.0-preview.9-Revit2025\Install.ps1
```

- `src/RevitCsvBridge.Core`: contratos, filtros, CSV, presets y planificación sin API de Revit.
- `src/Kebimsky/Kebimsky.csproj`: aplicación y ensamblado cargado por Revit.
- `src/Kebimsky/Services`: lectura y escritura en Revit 2023, 2025 y 2027, con adaptación de identificadores de 32 y 64 bits.
- `src/Kebimsky/ViewModels` y `Views`: interfaz WPF/MVVM no modal; `Services/RevitGatewayDispatcher.cs` envía el trabajo del modelo a Revit.
- `tests`: pruebas de regresión del núcleo en .NET 8, .NET 10 y .NET Framework 4.8.
- `tools/UiSmoke`: comprobación de interfaz y generación de imágenes de prueba.
- `installer`: generador del MSI por usuario; no forma parte de la DLL cargada en Revit.
- `scripts/BuildMsi.ps1` y `scripts/Test-Msi.ps1`: creación y comprobación del instalador.
- `TESTING.md`: estado real de las comprobaciones y pasos pendientes dentro de Revit.

Los errores se registran localmente en `%LOCALAPPDATA%\Kebimsky\Logs`. Los archivos `startup-AAAAMMDD.log` registran el inicio de la aplicación y los fallos al abrir la herramienta, incluso antes de crear su interfaz. Un fallo anterior a cargar la DLL solo aparece en los diarios de Revit. No se envían datos del modelo a servicios externos.

La cinta usa directamente la API de Revit. No se carga `Nice3point.Revit.Extensions`, para evitar el conflicto de sus versiones con el RevitLookup antiguo instalado en esta PC. Se conservan la plantilla, el SDK y Toolkit de Nice3point.

Para desactivar una instalación de Kebimsky, cierre Revit y cambie la extensión de `%APPDATA%\Autodesk\Revit\Addins\<año>\Kebimsky.addin` a `.addin.disabled`. Esto conserva las configuraciones y los archivos exportados. Las entregas históricas usan `RevitCsvBridge.addin`.
