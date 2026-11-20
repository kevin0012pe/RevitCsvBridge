param(
    [Parameter(Mandatory = $true)][string]$MsiPath,
    [Parameter(Mandatory = $true)][string]$PackageRoot,
    [Parameter(Mandatory = $true)][string]$MsiVersion,
    [string]$Revit2025PackageRoot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

# Read the authored database only. Never invoke msiexec or register the product.
function Read-MsiRows {
    param($Database, [string]$Sql, [string[]]$Columns)
    $view = $null
    try {
        $view = $Database.OpenView($Sql)
        [void]$view.Execute()
        while ($true) {
            $record = $view.Fetch()
            if ($null -eq $record) { break }
            try {
                $row = [ordered]@{}
                for ($index = 0; $index -lt $Columns.Count; $index++) {
                    $row[$Columns[$index]] = [string]$record.StringData($index + 1)
                }
                [pscustomobject]$row
            } finally { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) }
        }
    } finally {
        if ($null -ne $view) {
            [void]$view.Close()
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
        }
    }
}

function Assert-Msi {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw ('MSI no valido: ' + $Message) }
}

function Get-ExpectedPackage {
    param([string]$Path, [bool]$Combined)
    $root = (Resolve-Path -LiteralPath $Path).Path
    $info = Get-Content -LiteralPath (Join-Path $root 'package.json') -Raw | ConvertFrom-Json
    Assert-Msi ($info.name -eq 'Kebimsky' -and [string]$info.revit -in @('2023', '2025', '2027')) 'el paquete no corresponde a Kebimsky/Revit 2023, 2025 o 2027.'
    Assert-Msi ([string]$info.version -match '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') 'version del paquete no valida.'
    $year = [int]$info.revit
    $addinRoot = 'Autodesk\Revit\Addins\' + $year
    $registryKey = if ($Combined) {
        "Software\Kebimsky\Installer\Combined\Revit$year\Components"
    } elseif ($year -eq 2023) {
        'Software\Kebimsky\Installer\Components'
    } else {
        "Software\Kebimsky\Installer\Revit$year\Components"
    }
    [pscustomobject]@{
        Root = $root
        Info = $info
        Year = $year
        AddinRoot = $addinRoot
        PayloadRoot = $addinRoot + '\Kebimsky\' + $info.version
        ManifestDestination = $addinRoot + '\Kebimsky.addin'
        ManifestFileId = if ($Combined) { 'KebimskyManifest' + $year } else { 'KebimskyManifest' }
        RegistryKey = $registryKey
        Assembly = 'Kebimsky/' + $info.version + '/Kebimsky.dll'
    }
}

function Get-ExpectedDocumentation {
    param($ExpectedPackage)
    $root = $ExpectedPackage.Root
    $required = @('README.md','TESTING.md','LICENSE-TEMPLATE.md','THIRD-PARTY-NOTICES.md','package.json','packages.lock.json')
    $documentation = @($required | ForEach-Object { Get-Item -LiteralPath (Join-Path $root $_) })
    foreach ($optional in @('ELEMENTOS.md','MEMBRETES.md')) {
        $path = Join-Path $root $optional
        if (Test-Path -LiteralPath $path -PathType Leaf) { $documentation += Get-Item -LiteralPath $path }
    }
    foreach ($file in $documentation) {
        [pscustomobject]@{ Source = $file; Destination = $ExpectedPackage.PayloadRoot + '\Documentation\' + $file.Name }
    }
    $licenses = (Resolve-Path -LiteralPath (Join-Path $root 'licenses')).ProviderPath
    foreach ($file in Get-ChildItem -LiteralPath $licenses -File -Recurse) {
        $relative = $file.FullName.Substring($licenses.Length + 1)
        [pscustomobject]@{ Source = $file; Destination = $ExpectedPackage.PayloadRoot + '\Documentation\licenses\' + $relative }
    }
}

function Get-LongMsiName {
    param([string]$Name)
    # Target name precedes ':'; the long name follows an optional short-name '|'.
    ($Name.Split(':')[0]).Split('|')[-1]
}

function Get-ProfileRelativeDirectory {
    param([string]$DirectoryId, [hashtable]$DirectoryRows)
    $segments = New-Object 'System.Collections.Generic.List[string]'
    $visited = @{}
    $current = $DirectoryId
    while ($current -ne 'AppDataFolder') {
        Assert-Msi (-not [string]::IsNullOrEmpty($current)) 'un componente no termina en AppDataFolder.'
        Assert-Msi (-not $visited.ContainsKey($current)) 'hay un ciclo en Directory.'
        $visited[$current] = $true
        Assert-Msi ($DirectoryRows.ContainsKey($current)) ('directorio desconocido: ' + $current)
        $entry = $DirectoryRows[$current]
        $segment = Get-LongMsiName $entry.DefaultDir
        if ($segment -ne '.') {
            Assert-Msi ($segment -notmatch '[\\/:]' -and $segment -ne '..' -and $segment -notmatch '^\[') ('ruta de destino no permitida: ' + $segment)
            $segments.Insert(0, $segment)
        }
        $current = $entry.Directory_Parent
    }
    $segments -join '\'
}

function Export-MsiCabinet {
    param($Database, [string]$StreamName, [string]$Destination)
    $view = $null
    $record = $null
    $output = $null
    try {
        Assert-Msi ($StreamName -match '^[A-Za-z0-9_.-]+$') 'nombre de cabina no permitido.'
        $view = $Database.OpenView(('SELECT `Data` FROM `_Streams` WHERE `Name` = ''' + $StreamName + ''''))
        [void]$view.Execute()
        $record = $view.Fetch()
        Assert-Msi ($null -ne $record) ('cabina embebida ausente: ' + $StreamName)
        $output = [IO.File]::Open($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        while ($true) {
            # Format 1 preserves each byte as one BSTR character, including zero bytes.
            $chunk = [string]$record.ReadStream(1, 65536, 1)
            if ($chunk.Length -eq 0) { break }
            $bytes = New-Object byte[] $chunk.Length
            for ($index = 0; $index -lt $chunk.Length; $index++) { $bytes[$index] = [byte][char]$chunk[$index] }
            $output.Write($bytes, 0, $bytes.Length)
        }
    } finally {
        if ($null -ne $output) { $output.Dispose() }
        if ($null -ne $record) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($record) }
        if ($null -ne $view) {
            [void]$view.Close()
            [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($view)
        }
    }
}

function Initialize-CabinetReader {
    if ($null -ne ('Kebimsky.MsiVerification.CabinetReader' -as [type])) { return }
    # Enumerate without extracting first. Reject a cabinet with extra/path-like entries
    # before allowing expand.exe to write any files.
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
namespace Kebimsky.MsiVerification {
    public static class CabinetReader {
        private delegate uint CabinetCallback(IntPtr context, uint notification, IntPtr param1, IntPtr param2);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupIterateCabinetW(string file, uint reserved, CabinetCallback callback, IntPtr context);
        public static string[] ListFiles(string cabinet) {
            var names = new List<string>();
            bool spanning = false;
            CabinetCallback callback = delegate(IntPtr context, uint notification, IntPtr param1, IntPtr param2) {
                if (notification == 0x11) {
                    names.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(param1)));
                    return 2; // FILEOP_SKIP: enumerate; never extract through SetupAPI.
                }
                if (notification == 0x14) { spanning = true; return 11; }
                return 0;
            };
            bool success = SetupIterateCabinetW(cabinet, 0, callback, IntPtr.Zero);
            int error = Marshal.GetLastWin32Error();
            GC.KeepAlive(callback);
            if (spanning) throw new InvalidOperationException("Cabinet spanning is not supported.");
            if (!success) throw new Win32Exception(error, "Cannot enumerate cabinet.");
            return names.ToArray();
        }
    }
}
'@
}

$resolvedMsi = (Resolve-Path -LiteralPath $MsiPath).Path
Assert-Msi ($MsiVersion -match '^\d+\.\d+\.\d+$') 'MsiVersion debe tener tres numeros.'
$combined = ![string]::IsNullOrWhiteSpace($Revit2025PackageRoot)
$primaryPackage = Get-ExpectedPackage -Path $PackageRoot -Combined $combined
$expectedPackages = @($primaryPackage)
$yearlyUpgradeCodes = @{
    2023 = '{8AB449E1-4419-4E66-9E35-CC586C404709}'
    2025 = '{4B041202-B4A0-46C0-9D7D-0B799FBB1305}'
    2027 = '{A3259033-83D9-4E33-8841-2E38D39933C7}'
}
$expectedUpgradeCode = $yearlyUpgradeCodes[$primaryPackage.Year]
$expectedProductName = 'Kebimsky Tools para Revit ' + $primaryPackage.Year
if ($combined) {
    $secondaryPackage = Get-ExpectedPackage -Path $Revit2025PackageRoot -Combined $true
    Assert-Msi ($primaryPackage.Year -eq 2023 -and $secondaryPackage.Year -eq 2025 -and
        $primaryPackage.Info.version -ceq $secondaryPackage.Info.version) 'el instalador combinado requiere la misma entrega de Revit 2023 y 2025.'
    $expectedPackages += $secondaryPackage
    $expectedUpgradeCode = '{6E7EBE17-9CAF-4C9D-B8D0-66CB061518EE}'
    $expectedProductName = 'Kebimsky Tools para Revit 2023 y 2025'
}
$expectedRegistryKeys = @($expectedPackages | ForEach-Object { $_.RegistryKey })
$installer = $null
$database = $null
$summary = $null

try {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($resolvedMsi, 0)
    $summary = $installer.SummaryInformation($resolvedMsi, 0)
    $wordCount = [int]$summary.Property(15)
    Assert-Msi (($wordCount -band 8) -ne 0) 'el paquete permite solicitar elevacion de privilegios.'

    $tableNames = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Name` FROM `_Tables`' @('Name')) { $tableNames[$row.Name] = $true }
    foreach ($required in @('Property', 'Directory', 'Component', 'Registry', 'File', 'Media', 'Upgrade', 'InstallExecuteSequence', 'LaunchCondition')) {
        Assert-Msi ($tableNames.ContainsKey($required)) ('falta la tabla ' + $required)
    }

    $properties = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Property`, `Value` FROM `Property`' @('Property', 'Value')) { $properties[$row.Property] = $row.Value }
    Assert-Msi ([string]::IsNullOrEmpty([string]$properties['ALLUSERS'])) 'ALLUSERS debe estar ausente o vacio para la instalacion por usuario.'
    Assert-Msi ($properties['ProductVersion'] -eq $MsiVersion) 'ProductVersion no coincide con MsiVersion.'
    Assert-Msi ($properties['ProductName'] -eq $expectedProductName) 'ProductName no identifica la version de Revit del paquete.'
    Assert-Msi ($properties['UpgradeCode'] -eq $expectedUpgradeCode) 'UpgradeCode no corresponde a la familia estable del producto.'
    Assert-Msi ($properties['REBOOT'] -eq 'ReallySuppress') 'falta REBOOT=ReallySuppress.'
    Assert-Msi ($properties['MSIRESTARTMANAGERCONTROL'] -in @('Disable', 'DisableShutdown')) 'Restart Manager podria cerrar aplicaciones.'

    $directories = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`' @('Directory', 'Directory_Parent', 'DefaultDir')) { $directories[$row.Directory] = $row }
    Assert-Msi ($directories.ContainsKey('AppDataFolder')) 'no existe AppDataFolder.'
    if ($combined) {
        foreach ($expectedPackage in $expectedPackages) {
            $directoryId = 'Revit' + $expectedPackage.Year + 'Addins'
            Assert-Msi ((Get-ProfileRelativeDirectory $directoryId $directories) -eq $expectedPackage.AddinRoot) ('ruta Addins incorrecta para Revit ' + $expectedPackage.Year)
        }
    }
    $registry = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Registry`, `Root`, `Key`, `Component_` FROM `Registry`' @('Registry', 'Root', 'Key', 'Component_')) {
        Assert-Msi ([int]$row.Root -eq 1) 'se ha encontrado una escritura de registro fuera de HKCU.'
        Assert-Msi ($row.Key -in $expectedRegistryKeys) 'la clave de registro no corresponde a la version de Revit.'
        $registry[$row.Registry] = $row
    }
    $components = @{}
    $componentGuids = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Component`, `ComponentId`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`' @('Component', 'ComponentId', 'Directory_', 'Attributes', 'KeyPath')) {
        $relative = Get-ProfileRelativeDirectory $row.Directory_ $directories
        $owners = @($expectedPackages | Where-Object {
            $relative -eq $_.AddinRoot -or $relative.StartsWith($_.AddinRoot + '\', [StringComparison]::OrdinalIgnoreCase)
        })
        Assert-Msi ($owners.Count -eq 1) ('componente fuera de la carpeta del complemento: ' + $relative)
        Assert-Msi (([int]$row.Attributes -band 4) -ne 0) ('el componente debe tener keypath HKCU: ' + $row.Component)
        Assert-Msi ($registry.ContainsKey($row.KeyPath)) ('keypath de registro ausente: ' + $row.Component)
        Assert-Msi ($registry[$row.KeyPath].Component_ -eq $row.Component) ('keypath de otro componente: ' + $row.Component)
        Assert-Msi ($registry[$row.KeyPath].Key -eq $owners[0].RegistryKey) ('keypath de otra version de Revit: ' + $row.Component)
        if ($combined) {
            Assert-Msi (![string]::IsNullOrEmpty($row.ComponentId) -and !$componentGuids.ContainsKey($row.ComponentId)) ('identidad de componente ausente o duplicada: ' + $row.Component)
            $componentGuids[$row.ComponentId] = $true
        }
        $components[$row.Component] = [pscustomobject]@{ RelativeDirectory = $relative; Attributes = [int]$row.Attributes; ExpectedRegistryKey = $owners[0].RegistryKey }
    }
    if ($combined) {
        foreach ($entry in $registry.Values) {
            Assert-Msi ($components.ContainsKey($entry.Component_) -and
                $components[$entry.Component_].ExpectedRegistryKey -eq $entry.Key) ('escritura de registro asignada a otra version de Revit: ' + $entry.Registry)
        }
        Assert-Msi ($tableNames.ContainsKey('Feature') -and $tableNames.ContainsKey('FeatureComponents')) 'faltan tablas de la funcion obligatoria.'
        $features = @(Read-MsiRows $database 'SELECT `Feature`, `Level`, `Attributes` FROM `Feature`' @('Feature', 'Level', 'Attributes'))
        Assert-Msi ($features.Count -eq 1 -and [int]$features[0].Level -eq 1 -and
            ([int]$features[0].Attributes -band 16) -ne 0) 'ambos anos deben estar en una sola funcion obligatoria.'
        if ($tableNames.ContainsKey('Condition')) {
            $featureConditions = @(Read-MsiRows $database 'SELECT `Feature_` FROM `Condition`' @('Feature_'))
            Assert-Msi ($featureConditions.Count -eq 0) 'hay condiciones que pueden desactivar la funcion obligatoria.'
        }
        $featureMembers = @(Read-MsiRows $database 'SELECT `Feature_`, `Component_` FROM `FeatureComponents`' @('Feature_', 'Component_'))
        Assert-Msi ($featureMembers.Count -eq $components.Count) 'hay componentes fuera de la funcion obligatoria.'
        foreach ($member in $featureMembers) {
            Assert-Msi ($member.Feature_ -eq $features[0].Feature -and $components.ContainsKey($member.Component_)) 'asignacion de componente incorrecta en FeatureComponents.'
        }
    }

    $files = @(Read-MsiRows $database 'SELECT `File`, `Component_`, `FileName`, `FileSize`, `Sequence` FROM `File`' @('File', 'Component_', 'FileName', 'FileSize', 'Sequence'))
    $filesByPath = @{}
    foreach ($file in $files) {
        Assert-Msi ($components.ContainsKey($file.Component_)) ('componente del archivo ausente: ' + $file.File)
        $name = Get-LongMsiName $file.FileName
        Assert-Msi ($name -notmatch '[\\/:]' -and $name -ne '..') 'nombre de archivo de destino no permitido.'
        $destination = $components[$file.Component_].RelativeDirectory + '\' + $name
        Assert-Msi (-not $filesByPath.ContainsKey($destination)) ('destino duplicado: ' + $destination)
        Assert-Msi ($name -notmatch '^RevitAPI(UI)?\.dll$|^Nice3point\.Revit\.Extensions\.dll$') ('dependencia no distribuible: ' + $name)
        $filesByPath[$destination] = $file
    }
    $expectedPayloadPaths = @{}
    $expectedManifests = @{}
    $expectedDocumentation = @{}
    foreach ($expectedPackage in $expectedPackages) {
        $manifestDestination = $expectedPackage.ManifestDestination
        Assert-Msi ($filesByPath.ContainsKey($manifestDestination)) ('falta el manifiesto en la raiz Addins/' + $expectedPackage.Year + '.')
        Assert-Msi ($filesByPath[$manifestDestination].File -eq $expectedPackage.ManifestFileId) ('identificador de manifiesto incorrecto para Revit ' + $expectedPackage.Year)
        $expectedManifests[$manifestDestination] = $true
        foreach ($expected in $expectedPackage.Info.files) {
            $allowedFile = [string]$expected.name -match '^[A-Za-z0-9][A-Za-z0-9._-]*\.dll$' -or
                ($expectedPackage.Year -ge 2025 -and [string]$expected.name -eq 'Kebimsky.deps.json')
            Assert-Msi $allowedFile 'nombre de archivo no valido en el inventario.'
            $source = Join-Path (Join-Path $expectedPackage.Root 'payload') $expected.name
            Assert-Msi ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -eq $expected.sha256) ('SHA-256 incorrecto en el paquete: ' + $source)
            $destination = $expectedPackage.PayloadRoot + '\' + $expected.name
            Assert-Msi ($filesByPath.ContainsKey($destination)) ('falta un archivo de payload en el destino versionado: ' + $destination)
            Assert-Msi ([long]$filesByPath[$destination].FileSize -eq (Get-Item -LiteralPath $source).Length) ('tamano incorrecto en File: ' + $destination)
            Assert-Msi (-not $expectedPayloadPaths.ContainsKey($destination)) ('archivo repetido en el inventario: ' + $destination)
            $expectedPayloadPaths[$destination] = [string]$expected.sha256
        }
        Assert-Msi ($expectedPayloadPaths.ContainsKey($expectedPackage.PayloadRoot + '\Kebimsky.dll')) 'falta Kebimsky.dll en el inventario.'
        if ($expectedPackage.Year -ge 2025) {
            Assert-Msi ($expectedPayloadPaths.ContainsKey($expectedPackage.PayloadRoot + '\Kebimsky.deps.json')) 'falta Kebimsky.deps.json en el inventario.'
        }
        if ($combined) {
            foreach ($entry in Get-ExpectedDocumentation $expectedPackage) {
                $destination = $entry.Destination
                Assert-Msi ($filesByPath.ContainsKey($destination)) ('falta documentacion o un aviso de licencia: ' + $destination)
                Assert-Msi ([long]$filesByPath[$destination].FileSize -eq $entry.Source.Length) ('tamano incorrecto en File: ' + $destination)
                $expectedDocumentation[$destination] = (Get-FileHash -LiteralPath $entry.Source.FullName -Algorithm SHA256).Hash
            }
        }
    }
    foreach ($destination in $filesByPath.Keys) {
        if ($destination -match '\.(dll|deps\.json)$') {
            Assert-Msi ($expectedPayloadPaths.ContainsKey($destination)) ('archivo de payload fuera del inventario: ' + $destination)
        }
        if ($combined) {
            Assert-Msi ($expectedPayloadPaths.ContainsKey($destination) -or $expectedManifests.ContainsKey($destination) -or
                $expectedDocumentation.ContainsKey($destination)) ('archivo extra en el instalador: ' + $destination)
        }
    }

    $media = @(Read-MsiRows $database 'SELECT `DiskId`, `LastSequence`, `Cabinet` FROM `Media`' @('DiskId', 'LastSequence', 'Cabinet'))
    Assert-Msi ($media.Count -gt 0) 'no hay cabinas de archivos.'
    $streamNames = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Name` FROM `_Streams`' @('Name')) { $streamNames[$row.Name] = $true }
    $previousLast = 0
    foreach ($medium in ($media | Sort-Object { [int]$_.DiskId })) {
        Assert-Msi ($medium.Cabinet.StartsWith('#') -and $streamNames.ContainsKey($medium.Cabinet.Substring(1))) 'hay una cabina externa o ausente.'
        Assert-Msi ([int]$medium.LastSequence -gt $previousLast) 'secuencia Media no valida.'
        $previousLast = [int]$medium.LastSequence
    }
    foreach ($file in $files) { Assert-Msi ([int]$file.Sequence -ge 1 -and [int]$file.Sequence -le $previousLast) 'archivo sin cobertura de Media.' }

    $sequence = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Action`, `Condition`, `Sequence` FROM `InstallExecuteSequence`' @('Action', 'Condition', 'Sequence')) { $sequence[$row.Action] = $row }
    foreach ($action in @('FindRelatedProducts', 'InstallInitialize', 'RemoveExistingProducts', 'InstallFinalize')) { Assert-Msi ($sequence.ContainsKey($action)) ('falta la accion ' + $action) }
    Assert-Msi ([int]$sequence['RemoveExistingProducts'].Sequence -gt [int]$sequence['InstallInitialize'].Sequence -and [int]$sequence['RemoveExistingProducts'].Sequence -lt [int]$sequence['InstallFinalize'].Sequence) 'la actualizacion debe retirar el producto anterior dentro de la transaccion.'
    $upgradeRows = @(Read-MsiRows $database 'SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty` FROM `Upgrade`' @('UpgradeCode', 'VersionMin', 'VersionMax', 'Attributes', 'ActionProperty'))
    $older = @($upgradeRows | Where-Object { $_.UpgradeCode -eq $expectedUpgradeCode -and $_.VersionMax -eq $MsiVersion -and ([int]$_.Attributes -band 2) -eq 0 })
    $newer = @($upgradeRows | Where-Object { $_.UpgradeCode -eq $expectedUpgradeCode -and $_.VersionMin -eq $MsiVersion -and ([int]$_.Attributes -band 2) -ne 0 })
    Assert-Msi ($older.Count -gt 0 -and $newer.Count -gt 0) 'faltan reglas de actualizacion o deteccion de versiones superiores.'
    $launchConditions = @(Read-MsiRows $database 'SELECT `Condition`, `Description` FROM `LaunchCondition`' @('Condition', 'Description'))
    $blocksDowngrade = $false
    foreach ($condition in $launchConditions) {
        foreach ($newerRow in $newer) {
            if ($condition.Condition -match ('(?i)NOT\s+' + [regex]::Escape($newerRow.ActionProperty) + '\b')) { $blocksDowngrade = $true }
        }
    }
    Assert-Msi $blocksDowngrade 'no existe condicion que bloquee la instalacion de una version anterior.'
    if ($combined) {
        Assert-Msi ($sequence.ContainsKey('InstallFiles') -and
            [int]$sequence['RemoveExistingProducts'].Sequence -lt [int]$sequence['InstallFiles'].Sequence) 'la migracion debe retirar los instaladores anteriores antes de copiar los nuevos archivos.'
        foreach ($expectedPackage in $expectedPackages) {
            $year = $expectedPackage.Year
            $code = $yearlyUpgradeCodes[$year]
            $olderProperty = 'KEBIMSKY' + $year + 'OLD'
            $newerProperty = 'KEBIMSKY' + $year + 'NEW'
            $yearRows = @($upgradeRows | Where-Object { $_.UpgradeCode -eq $code })
            Assert-Msi ($yearRows.Count -eq 2) ('migracion incompleta para Revit ' + $year)
            $migration = @($yearRows | Where-Object {
                $_.ActionProperty -eq $olderProperty -and $_.VersionMax -eq $MsiVersion -and
                ([int]$_.Attributes -band 512) -ne 0 -and ([int]$_.Attributes -band 7) -eq 0 -and
                ([string]::IsNullOrEmpty($_.VersionMin) -or ($_.VersionMin -eq '0.0.0' -and ([int]$_.Attributes -band 256) -ne 0))
            })
            Assert-Msi ($migration.Count -eq 1) ('la migracion debe cubrir instalaciones existentes hasta la version actual de Revit ' + $year)
            $detectNewer = @($yearRows | Where-Object {
                $_.ActionProperty -eq $newerProperty -and $_.VersionMin -eq $MsiVersion -and
                [string]::IsNullOrEmpty($_.VersionMax) -and ([int]$_.Attributes -band 2) -ne 0 -and
                ([int]$_.Attributes -band 256) -eq 0
            })
            Assert-Msi ($detectNewer.Count -eq 1) ('falta detectar una version individual superior para Revit ' + $year)
            $newerCondition = @($launchConditions | Where-Object {
                $_.Condition -match ('(?i)^(?:Installed\s+OR\s+)?NOT\s+' + $newerProperty + '$')
            })
            Assert-Msi ($newerCondition.Count -eq 1) ('falta bloquear una version individual superior para Revit ' + $year)
        }
        $oldSuiteRows = @($upgradeRows | Where-Object { $_.UpgradeCode -eq '{A09D5595-B2E4-4BE1-ABBE-5EC32C2DDD2B}' })
        Assert-Msi ($oldSuiteRows.Count -eq 1 -and $oldSuiteRows[0].ActionProperty -eq 'KEBIMSKYOLDSUITE' -and
            ([int]$oldSuiteRows[0].Attributes -band 2) -ne 0 -and [string]::IsNullOrEmpty($oldSuiteRows[0].VersionMax) -and
            ([string]::IsNullOrEmpty($oldSuiteRows[0].VersionMin) -or ($oldSuiteRows[0].VersionMin -eq '0.0.0' -and ([int]$oldSuiteRows[0].Attributes -band 256) -ne 0))) 'el paquete combinado anterior solo debe detectarse y conservarse.'
        $oldSuiteCondition = @($launchConditions | Where-Object { $_.Condition -match '(?i)^Installed\s+OR\s+NOT\s+KEBIMSKYOLDSUITE$' })
        Assert-Msi ($oldSuiteCondition.Count -eq 1) 'falta bloquear la instalacion al coexistir con el paquete combinado anterior.'
    }

    $customActions = @()
    if ($tableNames.ContainsKey('CustomAction')) {
        $customActions = @(Read-MsiRows $database 'SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction`' @('Action', 'Type', 'Source', 'Target'))
        foreach ($action in $customActions) {
            $baseType = [int]$action.Type -band 63
            # WiX links native UI helpers even when a particular dialog is omitted.
            # Limit executable exceptions to these named, immediate WiX UI functions.
            $knownUiSource = $action.Source -match '^(?:WixUiCa|WixUIWixca)(?:_(?:X86|X64|A64))?$'
            $knownUiFunction = ($action.Action -match '^WixUIValidatePath(?:_(?:X86|X64|A64))?$' -and $action.Target -eq 'ValidatePath') -or
                ($action.Action -match '^WixUIPrintEula(?:_(?:X86|X64|A64))?$' -and $action.Target -eq 'PrintEula')
            $knownNativeUiAction = [int]$action.Type -in @(1, 65) -and $knownUiSource -and $knownUiFunction
            Assert-Msi ($baseType -in @(19, 35, 51) -or $knownNativeUiAction) ('accion personalizada ejecutable inesperada: ' + $action.Action)
        }
    }
    foreach ($table in @('ServiceInstall', 'ServiceControl', 'Environment', 'MoveFiles', 'RemoveRegistry')) {
        if ($tableNames.ContainsKey($table)) {
            $rows = @(Read-MsiRows $database ('SELECT * FROM `' + $table + '`') @('FirstColumn'))
            Assert-Msi ($rows.Count -eq 0) ('la tabla ' + $table + ' contiene cambios adicionales no permitidos.')
        }
    }

    Initialize-CabinetReader
    $verificationRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\msi-verification'
    [void](New-Item -ItemType Directory -Path $verificationRoot -Force)
    # OneDrive folders carry ReparsePoint without redirecting to another directory.
    Assert-Msi ([string]::IsNullOrEmpty([string](Get-Item -LiteralPath $verificationRoot).LinkType)) 'la carpeta de verificacion no puede ser un enlace.'
    # SetupAPI and expand.exe require short paths even on systems with long paths enabled.
    $inspectionDirectory = Join-Path $verificationRoot ([Guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $inspectionDirectory)
    $extractedDirectory = Join-Path $inspectionDirectory 'files'
    [void](New-Item -ItemType Directory -Path $extractedDirectory)
    $expectedIds = @{}
    foreach ($file in $files) {
        Assert-Msi ($file.File -match '^[A-Za-z_][A-Za-z0-9_.]*$') 'identificador File no seguro para extraer la cabina.'
        $expectedIds[$file.File] = $file
    }
    $extractedIds = @{}
    $expandPath = Join-Path $env:SystemRoot 'System32\expand.exe'
    $previousLast = 0
    foreach ($medium in ($media | Sort-Object { [int]$_.DiskId })) {
        $cabinetName = $medium.Cabinet.Substring(1)
        $cabinetPath = Join-Path $inspectionDirectory $cabinetName
        Export-MsiCabinet $database $cabinetName $cabinetPath
        $members = @([Kebimsky.MsiVerification.CabinetReader]::ListFiles($cabinetPath))
        $expectedCabinetIds = @{}
        foreach ($file in $files) {
            if ([int]$file.Sequence -gt $previousLast -and [int]$file.Sequence -le [int]$medium.LastSequence) { $expectedCabinetIds[$file.File] = $true }
        }
        Assert-Msi ($members.Count -eq $expectedCabinetIds.Count) 'el contenido real de la cabina no coincide con Media/File.'
        foreach ($member in $members) {
            Assert-Msi ($member -match '^[A-Za-z_][A-Za-z0-9_.]*$' -and $expectedCabinetIds.ContainsKey($member)) ('entrada no permitida en la cabina: ' + $member)
            Assert-Msi (-not $extractedIds.ContainsKey($member)) ('entrada de cabina repetida: ' + $member)
            $extractedIds[$member] = $true
        }
        $expandLog = & $expandPath $cabinetPath '-F:*' $extractedDirectory 2>&1
        Assert-Msi ($LASTEXITCODE -eq 0) ('expand.exe no pudo extraer la cabina: ' + ($expandLog -join ' '))
        $expandLog | Out-File -LiteralPath (Join-Path $inspectionDirectory ($cabinetName + '.expand.txt')) -Encoding UTF8
        $previousLast = [int]$medium.LastSequence
    }
    Assert-Msi ($extractedIds.Count -eq $files.Count) 'no se extrajeron todos los archivos.'
    foreach ($file in $files) {
        $extracted = Join-Path $extractedDirectory $file.File
        Assert-Msi ([IO.File]::Exists($extracted) -and (Get-Item -LiteralPath $extracted).Length -eq [long]$file.FileSize) ('archivo extraido ausente o incompleto: ' + $file.File)
    }
    foreach ($destination in $expectedPayloadPaths.Keys) {
        $file = $filesByPath[$destination]
        $actualHash = (Get-FileHash -LiteralPath (Join-Path $extractedDirectory $file.File) -Algorithm SHA256).Hash
        Assert-Msi ($actualHash -eq $expectedPayloadPaths[$destination]) ('SHA-256 incorrecto dentro del MSI: ' + $destination)
    }
    foreach ($destination in $expectedDocumentation.Keys) {
        $file = $filesByPath[$destination]
        $actualHash = (Get-FileHash -LiteralPath (Join-Path $extractedDirectory $file.File) -Algorithm SHA256).Hash
        Assert-Msi ($actualHash -eq $expectedDocumentation[$destination]) ('SHA-256 incorrecto dentro del MSI: ' + $destination)
    }
    $manifestSettings = New-Object System.Xml.XmlReaderSettings
    $manifestSettings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $manifestSettings.XmlResolver = $null
    $installations = @(foreach ($expectedPackage in $expectedPackages) {
        $manifestFile = $filesByPath[$expectedPackage.ManifestDestination]
        $manifestReader = [Xml.XmlReader]::Create((Join-Path $extractedDirectory $manifestFile.File), $manifestSettings)
        try {
            $manifest = New-Object Xml.XmlDocument
            $manifest.XmlResolver = $null
            $manifest.Load($manifestReader)
        } finally { $manifestReader.Dispose() }
        $addinNodes = @($manifest.SelectNodes('/RevitAddIns/AddIn'))
        Assert-Msi ($addinNodes.Count -eq 1) 'el manifiesto extraido debe declarar exactamente un complemento.'
        $addin = $addinNodes[0]
        $assembly = [string]$addin.Assembly
        Assert-Msi ($addin.Type -eq 'Application' -and [string]$addin.SelectSingleNode('Name').InnerText -eq 'Kebimsky' -and [string]$addin.AddInId -eq '39F68C95-83D0-4DDE-A845-9B75CE4A6143' -and [string]$addin.FullClassName -eq 'Kebimsky.Application') 'el manifiesto extraido no corresponde al complemento.'
        Assert-Msi ($assembly -eq $expectedPackage.Assembly) ('el manifiesto no apunta a la DLL versionada mediante una ruta relativa para Revit ' + $expectedPackage.Year)
        [pscustomobject][ordered]@{
            revit = $expectedPackage.Year
            profileDestination = '%APPDATA%\' + $expectedPackage.AddinRoot
            payloadFileCount = @($expectedPackage.Info.files).Count
            payloadDllCount = @($expectedPackage.Info.files | Where-Object { $_.name -match '\.dll$' }).Count
            embeddedManifestAssembly = $assembly
        }
    })

    $report = [ordered]@{
        msi = $resolvedMsi
        msiSha256 = (Get-FileHash -LiteralPath $resolvedMsi -Algorithm SHA256).Hash
        packageVersion = [string]$primaryPackage.Info.version
        revit = if ($combined) { @($expectedPackages.Year) } else { $primaryPackage.Year }
        msiVersion = $MsiVersion
        productCode = [string]$properties['ProductCode']
        upgradeCode = [string]$properties['UpgradeCode']
        perUser = $true
        limitedPrivileges = $true
        profileDestination = if ($combined) { @($installations | ForEach-Object { $_.profileDestination }) } else { $installations[0].profileDestination }
        fileCount = $files.Count
        payloadFileCount = ($installations | Measure-Object -Property payloadFileCount -Sum).Sum
        payloadDllCount = ($installations | Measure-Object -Property payloadDllCount -Sum).Sum
        embeddedCabinetCount = $media.Count
        embeddedPayloadSha256Verified = $true
        embeddedManifestAssembly = if ($combined) { @($installations | ForEach-Object { $_.embeddedManifestAssembly }) } else { $installations[0].embeddedManifestAssembly }
        inspectionDirectory = $inspectionDirectory
        downgradeBlocked = $true
        restartManagerShutdownDisabled = $true
        rebootSuppressed = $true
        verification = 'Read-only MSI database validation and offline cabinet extraction; every embedded payload file matches the package SHA-256 inventory and the embedded manifest points to its versioned DLL. Installation/upgrade/uninstallation in a standard-user session remain to be tested.'
    }
    if ($combined) {
        $report.installations = $installations
        $report.singleMandatoryFeature = $true
        $report.documentationSha256Verified = $true
        $report.legacyYearlyUpgradeRulesVerified = $true
        $report.legacySuiteProtected = $true
    }
    $report | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath ($resolvedMsi + '.validation.json') -Encoding UTF8
    Write-Output ('MSI verificado sin instalar: perUser, privilegios limitados, ' + $files.Count + ' archivos, actualizacion y bloqueo de versiones anteriores. Informe: ' + $resolvedMsi + '.validation.json')
} finally {
    foreach ($comObject in @($summary, $database, $installer)) {
        if ($null -ne $comObject) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($comObject) }
    }
}
