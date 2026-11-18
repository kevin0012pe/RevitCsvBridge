param(
    [Parameter(Mandatory = $true)][string]$MsiPath,
    [Parameter(Mandatory = $true)][string]$PackageRoot,
    [Parameter(Mandatory = $true)][string]$MsiVersion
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
$resolvedPackage = (Resolve-Path -LiteralPath $PackageRoot).Path
Assert-Msi ($MsiVersion -match '^\d+\.\d+\.\d+$') 'MsiVersion debe tener tres numeros.'
$package = Get-Content -LiteralPath (Join-Path $resolvedPackage 'package.json') -Raw | ConvertFrom-Json
Assert-Msi ($package.name -eq 'Kebimsky' -and [string]$package.revit -in @('2023', '2025', '2027')) 'el paquete no corresponde a Kebimsky/Revit 2023, 2025 o 2027.'
Assert-Msi ([string]$package.version -match '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') 'version del paquete no valida.'
$expectedUpgradeCode = switch ([int]$package.revit) {
    2023 { '{8AB449E1-4419-4E66-9E35-CC586C404709}' }
    2025 { '{4B041202-B4A0-46C0-9D7D-0B799FBB1305}' }
    2027 { '{A3259033-83D9-4E33-8841-2E38D39933C7}' }
}
$expectedRegistryKey = if ([int]$package.revit -eq 2023) {
    'Software\Kebimsky\Installer\Components'
} else {
    'Software\Kebimsky\Installer\Revit' + $package.revit + '\Components'
}
$addinRelativeRoot = 'Autodesk\Revit\Addins\' + $package.revit
$payloadRelativeRoot = $addinRelativeRoot + '\Kebimsky\' + $package.version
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
    Assert-Msi ($properties['ProductName'] -eq ('Kebimsky Tools para Revit ' + $package.revit)) 'ProductName no identifica la version de Revit del paquete.'
    Assert-Msi ($properties['UpgradeCode'] -eq $expectedUpgradeCode) 'UpgradeCode no corresponde a la familia estable del producto.'
    Assert-Msi ($properties['REBOOT'] -eq 'ReallySuppress') 'falta REBOOT=ReallySuppress.'
    Assert-Msi ($properties['MSIRESTARTMANAGERCONTROL'] -in @('Disable', 'DisableShutdown')) 'Restart Manager podria cerrar aplicaciones.'

    $directories = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`' @('Directory', 'Directory_Parent', 'DefaultDir')) { $directories[$row.Directory] = $row }
    Assert-Msi ($directories.ContainsKey('AppDataFolder')) 'no existe AppDataFolder.'
    $registry = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Registry`, `Root`, `Key`, `Component_` FROM `Registry`' @('Registry', 'Root', 'Key', 'Component_')) {
        Assert-Msi ([int]$row.Root -eq 1) 'se ha encontrado una escritura de registro fuera de HKCU.'
        Assert-Msi ($row.Key -eq $expectedRegistryKey) 'la clave de registro no corresponde a la version de Revit.'
        $registry[$row.Registry] = $row
    }
    $components = @{}
    foreach ($row in Read-MsiRows $database 'SELECT `Component`, `Directory_`, `Attributes`, `KeyPath` FROM `Component`' @('Component', 'Directory_', 'Attributes', 'KeyPath')) {
        $relative = Get-ProfileRelativeDirectory $row.Directory_ $directories
        Assert-Msi ($relative -eq $addinRelativeRoot -or $relative.StartsWith($addinRelativeRoot + '\', [StringComparison]::OrdinalIgnoreCase)) ('componente fuera de la carpeta del complemento: ' + $relative)
        Assert-Msi (([int]$row.Attributes -band 4) -ne 0) ('el componente debe tener keypath HKCU: ' + $row.Component)
        Assert-Msi ($registry.ContainsKey($row.KeyPath)) ('keypath de registro ausente: ' + $row.Component)
        Assert-Msi ($registry[$row.KeyPath].Component_ -eq $row.Component) ('keypath de otro componente: ' + $row.Component)
        $components[$row.Component] = [pscustomobject]@{ RelativeDirectory = $relative; Attributes = [int]$row.Attributes }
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
    $manifestDestination = $addinRelativeRoot + '\Kebimsky.addin'
    Assert-Msi ($filesByPath.ContainsKey($manifestDestination)) ('falta el manifiesto en la raiz Addins/' + $package.revit + '.')
    $expectedPayloadPaths = @{}
    foreach ($expected in $package.files) {
        $allowedFile = [string]$expected.name -match '^[A-Za-z0-9][A-Za-z0-9._-]*\.dll$' -or
            ([int]$package.revit -ge 2025 -and [string]$expected.name -eq 'Kebimsky.deps.json')
        Assert-Msi $allowedFile 'nombre de archivo no valido en el inventario.'
        $source = Join-Path (Join-Path $resolvedPackage 'payload') $expected.name
        Assert-Msi ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -eq $expected.sha256) ('SHA-256 incorrecto en el paquete: ' + $expected.name)
        $destination = $payloadRelativeRoot + '\' + $expected.name
        Assert-Msi ($filesByPath.ContainsKey($destination)) ('falta un archivo de payload en el destino versionado: ' + $expected.name)
        Assert-Msi ([long]$filesByPath[$destination].FileSize -eq (Get-Item -LiteralPath $source).Length) ('tamano incorrecto en File: ' + $expected.name)
        Assert-Msi (-not $expectedPayloadPaths.ContainsKey($destination)) ('archivo repetido en el inventario: ' + $expected.name)
        $expectedPayloadPaths[$destination] = $true
    }
    Assert-Msi ($expectedPayloadPaths.ContainsKey($payloadRelativeRoot + '\Kebimsky.dll')) 'falta Kebimsky.dll en el inventario.'
    if ([int]$package.revit -ge 2025) {
        Assert-Msi ($expectedPayloadPaths.ContainsKey($payloadRelativeRoot + '\Kebimsky.deps.json')) 'falta Kebimsky.deps.json en el inventario.'
    }
    foreach ($destination in $filesByPath.Keys) {
        if ($destination -match '\.(dll|deps\.json)$') {
            Assert-Msi ($expectedPayloadPaths.ContainsKey($destination)) ('archivo de payload fuera del inventario: ' + $destination)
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
    foreach ($expected in $package.files) {
        $file = $filesByPath[$payloadRelativeRoot + '\' + $expected.name]
        $actualHash = (Get-FileHash -LiteralPath (Join-Path $extractedDirectory $file.File) -Algorithm SHA256).Hash
        Assert-Msi ($actualHash -eq $expected.sha256) ('SHA-256 incorrecto dentro del MSI: ' + $expected.name)
    }
    $manifestFile = $filesByPath[$manifestDestination]
    $manifestSettings = New-Object System.Xml.XmlReaderSettings
    $manifestSettings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $manifestSettings.XmlResolver = $null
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
    Assert-Msi ($assembly -eq ('Kebimsky/' + $package.version + '/Kebimsky.dll')) 'el manifiesto extraido no apunta a la DLL versionada mediante una ruta relativa.'

    $report = [ordered]@{
        msi = $resolvedMsi
        msiSha256 = (Get-FileHash -LiteralPath $resolvedMsi -Algorithm SHA256).Hash
        packageVersion = [string]$package.version
        revit = [int]$package.revit
        msiVersion = $MsiVersion
        productCode = [string]$properties['ProductCode']
        upgradeCode = [string]$properties['UpgradeCode']
        perUser = $true
        limitedPrivileges = $true
        profileDestination = '%APPDATA%\' + $addinRelativeRoot
        fileCount = $files.Count
        payloadFileCount = @($package.files).Count
        payloadDllCount = @($package.files | Where-Object { $_.name -match '\.dll$' }).Count
        embeddedCabinetCount = $media.Count
        embeddedPayloadSha256Verified = $true
        embeddedManifestAssembly = $assembly
        inspectionDirectory = $inspectionDirectory
        downgradeBlocked = $true
        restartManagerShutdownDisabled = $true
        rebootSuppressed = $true
        verification = 'Read-only MSI database validation and offline cabinet extraction; every embedded payload file matches the package SHA-256 inventory and the embedded manifest points to its versioned DLL. Installation/upgrade/uninstallation in a standard-user session remain to be tested.'
    }
    $report | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath ($resolvedMsi + '.validation.json') -Encoding UTF8
    Write-Output ('MSI verificado sin instalar: perUser, privilegios limitados, ' + $files.Count + ' archivos, actualizacion y bloqueo de versiones anteriores. Informe: ' + $resolvedMsi + '.validation.json')
} finally {
    foreach ($comObject in @($summary, $database, $installer)) {
        if ($null -ne $comObject) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($comObject) }
    }
}
