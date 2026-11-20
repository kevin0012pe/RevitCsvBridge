# Pisos y falso cielo raso desde rooms

Dos botones en **Kebimsky → Habitaciones**. Los dos leen el mismo tipo de CSV, recorren los rooms del nivel de la planta activa y escriben un reporte. No guardan el modelo, no borran nada y no modifican elementos que ya existían.

| Botón | Qué crea | Contorno | Desfase |
| --- | --- | --- | --- |
| Pisos desde rooms | `Floor` arquitectónico (no estructural) | La cara de cálculo de rooms tal como está en el modelo | 0 |
| Cielo raso desde rooms | `Ceiling` | Siempre la cara interior del muro (`Finish`), aunque el modelo calcule el área por otro plano | `altura_m` sobre el nivel del room |

Revit 2023 es el objetivo (Hospital Antonio Lorena). El mismo código compila en la configuración de 2025; no hace falta otro proyecto.

## CSV

UTF-8, con o sin BOM. Separador coma o punto y coma: se decide con la fila de encabezados. Columnas reconocidas:

| Columna | La usa | Contenido |
| --- | --- | --- |
| `numero_room` | los dos | Número del room, tal cual, sin quitar ceros |
| `tipo_piso` | Pisos | Nombre exacto del `FloorType` |
| `tipo_cielo` | Cielo raso | Nombre exacto del `CeilingType` |
| `altura_m` | Cielo raso | Altura sobre el nivel, en metros |

El resto de columnas se ignora. Un mismo archivo puede alimentar los dos comandos: pisos no mira `tipo_cielo` ni `altura_m`, y cielo raso no mira `tipo_piso`. También vale un CSV solo con las columnas de un comando. Ejemplo: [configs/Pisos-y-cielos.csv](../configs/Pisos-y-cielos.csv).

`altura_m` acepta `2.70` y `2,70`. Si el separador es punto y coma, la coma decimal se queda dentro del campo (`2,70`). Si el separador es coma, escriba `2.70` o ponga la coma decimal entre comillas (`"2,70"`). Una altura vacía, negativa o que no es un número no crea el cielo y queda en el reporte. Cero es un desfase válido.

Un room sin fila, o con un tipo que no está cargado con ese nombre exacto, no se crea y se reporta. Si el mismo número aparece con dos tipos distintos (o dos alturas), ese room es un error y no se crea; el otro acabado del mismo archivo no se entera.

## Qué rooms entran

Hace falta una vista de planta activa. El nivel es el `GenLevel` de esa vista. Se toman los rooms de ese nivel que están en la fase de la vista (nuevos, existentes o temporales). No entra un room de otra fase ni uno que solo vive en una opción de diseño secundaria.

Se saltan, y se anotan, los rooms sin colocar, los de área 0 sin contorno (sin cerrar) y los de área 0 que sí tienen contorno (redundantes). El área 0 es la que calcula el modelo.

## Si el room ya tiene piso o cielo

Se salta cuando ya hay un `Floor` o un `Ceiling` de ese nivel cuyo punto interior cae dentro del room (`Room.IsPointInRoom`). El punto sale de la cara superior del sólido; si la geometría no lo da, se usa el centro de la caja. No se escribe ningún parámetro en el modelo.

Esa prueba es la mínima que no toca el archivo. Falla si el piso es en L y el punto cae fuera del room, o si un solo piso cubre varios rooms y el punto solo cae en uno. Un parámetro compartido opcional en el piso y en el cielo (por ejemplo `Kebimsky.RoomUniqueId`, con el `UniqueId` del room) sería más estable. No se agregó: crearía un parámetro en el modelo y no se pidió.

## Reporte

El botón no pregunta dónde guardarlo. Lo deja junto al CSV:

- `nombre-pisos-reporte.csv`
- `nombre-cielos-reporte.csv`

UTF-8 con BOM, separador coma y decimales con punto. Columnas: número, nombre, acción (`creado`, `saltado` o `error`), motivo, id, área del room y área del elemento, en m². El de cielo raso añade `altura_m`. Si un room produce más de un loop exterior, los id van separados por `;` y las áreas se suman.

La operación es una sola transacción (`Kebimsky - Pisos desde rooms` o `Kebimsky - Falso cielo raso desde rooms`). Un room que Revit rechaza se anota y el resto sigue. Deshacer en Revit revierte todo el lote. El comando no llama a Guardar.

## Desde el botón

1. Abra la planta del nivel.
2. **Kebimsky → Habitaciones → Pisos desde rooms** o **Cielo raso desde rooms**.
3. Elija el CSV. El resumen aparece en un cuadro de diálogo y el detalle queda en el reporte.

## Sin interfaz

La lógica es pública y no muestra diálogos. Tiene que correr en el hilo de la API, con la planta activa y sin una transacción abierta (el método abre la suya). Desde código enviado a Revit, por ejemplo `send_code`:

```csharp
Document documento = uiApp.ActiveUIDocument.Document;

var pisos = Kebimsky.Rooms.RoomFloorCreator.Create(
    documento,
    @"C:\Temp\Pisos-y-cielos.csv",
    @"C:\Temp\pisos-reporte.csv");

var cielos = Kebimsky.Rooms.RoomCeilingCreator.Create(
    documento,
    @"C:\Temp\Pisos-y-cielos.csv",
    @"C:\Temp\cielos-reporte.csv");

// pisos.Summary, pisos.Created, pisos.Skipped, pisos.Errors, pisos.Rows
// cielos.Summary
```

`RoomFloorCreator.Create` y `RoomCeilingCreator.Create` reciben el `Document`, la ruta del CSV y la ruta del reporte, y devuelven `RoomFinishRunResult`.

## Compilar e instalar en Revit 2023

Hace falta el SDK de .NET 10 y las DLL de la API en `C:\Program Files\Autodesk\Revit 2023` (o `-p:RevitInstallPath="C:\ruta\API"`). No se suben DLL, instaladores ni secretos al repositorio.

```powershell
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R23 -p:DeployAddin=false -p:RestoreLockedMode=true
dotnet build src/Kebimsky/Kebimsky.csproj -c Release.R25 -p:DeployAddin=false -p:RestoreLockedMode=true
```

La DLL de 2023 queda en `src/Kebimsky/bin/Release.R23/Kebimsky.dll`, junto con sus dependencias (no están ahí `RevitAPI.dll` ni `RevitAPIUI.dll`). La de 2025 queda en `src/Kebimsky/bin/Release.R25/` e incluye `Kebimsky.deps.json`.

### Copia manual (2023)

Cierre Revit. Copie `Kebimsky.dll` y las demás DLL de esa carpeta de salida a:

`%APPDATA%\Autodesk\Revit\Addins\2023\Kebimsky\`

Copie `src/Kebimsky/Kebimsky.addin` a:

`%APPDATA%\Autodesk\Revit\Addins\2023\Kebimsky.addin`

El manifiesto apunta a `Kebimsky\Kebimsky.dll`, relativo a la carpeta `Addins\2023`. Reinicie Revit. Para 2025 es el mismo esquema bajo `Addins\2025`, incluyendo `Kebimsky.deps.json` y `Kebimsky.runtimeconfig.json` si la compilación lo generó.

### MSI por usuario

`installer/wix/Kebimsky.PerUser.wixproj` usa el SDK de WiX 5 por NuGet. No hace falta instalar WiX aparte. El paquete es perUser: escribe en `%APPDATA%\Autodesk\Revit\Addins\2023` y `\2025`, no pide administrador y no instala para todos los usuarios. `UpgradeCode` fijo `6E7EBE17-9CAF-4C9D-B8D0-66CB061518EE` (el del MSI combinado que ya usaba Kebimsky). `MajorUpgrade` sustituye esa instalación y retira las instalaciones viejas por año (`8AB449E1-4419-4E66-9E35-CC586C404709` y `4B041202-B4A0-46C0-9D7D-0B799FBB1305`) para no dejar dos copias. La desinstalación quita el manifiesto, las DLL y las claves HKCU del componente.

Suba `KebimskyMsiVersion` en cada entrega (tres o cuatro números, mayor que el MSI ya instalado; la base de este archivo es `0.1.24.0`).

```powershell
dotnet build installer/wix/Kebimsky.PerUser.wixproj -c Release -p:KebimskyMsiVersion=0.1.24.0
```

El MSI queda en `installer/wix/bin/x64/Release/Kebimsky-PerUser.msi`. Si WiX lo deja en otra carpeta, la ruta sale en el log de `dotnet build`. Hay que haber compilado antes Release.R23 y Release.R25. WiX 5 solo termina el MSI en Windows: en Linux avisa que no soporta esa plataforma y el enlace no llega a generarse. Si las DLL quedaron en otra ruta:

```powershell
dotnet build installer/wix/Kebimsky.PerUser.wixproj -c Release -p:KebimskyMsiVersion=0.1.24.0 -p:R23Bin="C:\salida\2023\" -p:R25Bin="C:\salida\2025\"
```

Las dos rutas llevan barra final. Cierre Revit antes de instalar, actualizar o desinstalar. El MSI no redistribuye `RevitAPI.dll`.

Los scripts `scripts/BuildPackage.ps1` y `scripts/BuildMsi.ps1` siguen generando el paquete completo anterior (licencias, carpeta con versión y documentación). Este `.wixproj` es el instalador directo de la DLL y el manifiesto.

## Qué falta probar dentro de Revit

En esta rama no se abrió Revit. Falta, en una copia del modelo del hospital y también en un proyecto vacío de 2025:

- planta activa, rooms sin colocar, sin cerrar, redundantes y de otra fase
- CSV con coma, con punto y coma y con `altura_m` en coma decimal
- piso y cielo con huecos, y un room que ya tiene piso o cielo
- deshacer la transacción completa y comprobar que el modelo no se guardó solo
- los dos botones y las dos llamadas estáticas
- instalar, actualizar y desinstalar el MSI con el usuario actual, sin elevación
