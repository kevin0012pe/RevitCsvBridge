# Relevo — cursor/pisos-desde-rooms-3b40

En el repositorio no estaban `AGENTS.md`, `plantillas/AGENTS-Kebimsky.md` ni notas previas en `docs/relevos/`. Este archivo deja el estado de la rama para quien la continúe. La rama no se fusiona a `main` desde aquí.

## Qué hay

- **Kebimsky → Habitaciones → Pisos desde rooms** y **Cielo raso desde rooms**.
- Lógica sin UI: `Kebimsky.Rooms.RoomFloorCreator.Create` y `Kebimsky.Rooms.RoomCeilingCreator.Create` (`Document`, ruta CSV, ruta de reporte) → `RoomFinishRunResult`.
- CSV, alturas y reporte compartidos en `src/RevitCsvBridge.Core/RoomFinishCsv.cs`. El recorrido de rooms, el contorno y la transacción están en `src/Kebimsky/Rooms/RoomFinishRunner.cs`. Los botones solo piden el archivo y muestran el resumen.
- Ejemplo: `configs/Pisos-y-cielos.csv`. Guía: `docs/pisos-y-cielos.md`.
- MSI por usuario: `installer/wix/Kebimsky.PerUser.wixproj` (WiX 5 por NuGet). `UpgradeCode` `6E7EBE17-9CAF-4C9D-B8D0-66CB061518EE`. También retira los UpgradeCode por año `8AB449E1-4419-4E66-9E35-CC586C404709` (2023) y `4B041202-B4A0-46C0-9D7D-0B799FBB1305` (2025). No toca la suite vieja `A09D5595-B2E4-4BE1-ABBE-5EC32C2DDD2B`: si está instalada, el MSI se niega a correr.

## Decisiones

- Pisos: cara de room que ya tiene el modelo (`AreaVolumeSettings`). Cielo raso: siempre `SpatialElementBoundaryLocation.Finish`.
- Varios loops: el de mayor área que no cae dentro de otro es exterior; el resto son huecos. Un exterior distinto genera otro piso o cielo en la misma subtransacción.
- Room con área 0: sin loops se anota «sin cerrar»; con loops, «redundante». Revit no ofrece un flag directo.
- Ya existe un piso o cielo si un elemento de ese nivel tiene un punto interior dentro del room. Un parámetro compartido `Kebimsky.RoomUniqueId` en el piso y en el cielo sería más firme (pisos en L, un elemento que tapa varios rooms). No se creó.
- Una transacción por comando. El fallo de un room revierte solo su subtransacción. No se guarda el RVT.
- `altura_m` ≥ 0. Con separador `;`, la coma es decimal. Con separador `,`, la coma decimal va entre comillas o se usa punto.
- El MSI copia lo que haya junto a `Kebimsky.dll` excepto `RevitAPI.dll`, `RevitAPIUI.dll` y `Nice3point.Revit.Extensions.dll`. La versión de partida del paquete es `0.1.24.0`; hay que subirla en la próxima entrega.

## Verificado aquí

- 78/78 pruebas del núcleo en .NET 8 y .NET 10.
- Compilación `Release.R25` limpia con las referencias NuGet de la API 2025.1.0, sin cambiar el csproj.
- `Release.R23` no cerró: WPF/XAML no compila en este Linux. El MSI tampoco: WiX 5 declara que solo soporta Windows.

## Cómo seguir

Compilar y empaquetar, en Windows, con los comandos de `docs/pisos-y-cielos.md`. Probar dentro de Revit 2023 (copia del hospital) y 2025: planta activa, rooms ignorados, huecos, CSV mixto, deshacer, y el MSI perUser (instalar, subir versión, desinstalar) sin elevación. Los dos métodos estáticos se pueden disparar con `send_code` sin abrir los botones.
