param([string]$PackageRoot = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$packagePath = (Resolve-Path -LiteralPath $PackageRoot).Path
$payloadPath = Join-Path $packagePath 'payload'
$sourceDll = Join-Path $payloadPath 'Kebimsky.dll'
if (-not (Test-Path -LiteralPath $sourceDll)) { throw 'El paquete no contiene payload\Kebimsky.dll.' }
$packageInfo = Get-Content -LiteralPath (Join-Path $packagePath 'package.json') -Raw | ConvertFrom-Json
if ($packageInfo.name -ne 'Kebimsky' -or [string]$packageInfo.revit -notin @('2023', '2025', '2027')) {
    throw 'El paquete debe corresponder a Kebimsky para Revit 2023, 2025 o 2027.'
}
if ($packageInfo.version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') { throw 'La versión del paquete no es válida.' }
$addinRoot = Join-Path $env:APPDATA ('Autodesk\Revit\Addins\' + $packageInfo.revit)
$relativeAssembly = 'Kebimsky/' + $packageInfo.version + '/Kebimsky.dll'
$versionRoot = Join-Path $addinRoot ('Kebimsky/' + $packageInfo.version)
$manifestPath = Join-Path $addinRoot 'Kebimsky.addin'
if (Test-Path -LiteralPath $manifestPath) {
    [xml]$existing = Get-Content -LiteralPath $manifestPath -Raw
    if ([string]$existing.RevitAddIns.AddIn.AddInId -ne '39F68C95-83D0-4DDE-A845-9B75CE4A6143') {
        throw 'Existe un manifiesto con este nombre y otro identificador. No se reemplazó.'
    }
}
$legacyManifestPath = Join-Path $addinRoot 'RevitCsvBridge.addin'
$disableLegacyManifest = $false
if (Test-Path -LiteralPath $legacyManifestPath) {
    [xml]$legacyManifest = Get-Content -LiteralPath $legacyManifestPath -Raw
    $legacyAddins = @($legacyManifest.RevitAddIns.AddIn)
    $sameAddin = @($legacyAddins | Where-Object { [string]$_.AddInId -eq '39F68C95-83D0-4DDE-A845-9B75CE4A6143' })
    if ($sameAddin.Count -gt 0) {
        if ($legacyAddins.Count -ne 1) {
            throw 'El manifiesto anterior registra otros complementos y no se puede desactivar automáticamente.'
        }
        $disableLegacyManifest = $true
    }
}
$payloadFiles = @(Get-ChildItem -LiteralPath $payloadPath -File)
if (@($packageInfo.files).Count -ne $payloadFiles.Count) { throw 'El contenido del paquete no coincide con su inventario.' }
if ([int]$packageInfo.revit -ge 2025 -and -not [IO.File]::Exists((Join-Path $payloadPath 'Kebimsky.deps.json'))) {
    throw 'El paquete debe incluir Kebimsky.deps.json para resolver las dependencias de .NET.'
}
foreach ($file in $payloadFiles) {
    $allowedFile = $file.Name -match '^[A-Za-z0-9][A-Za-z0-9._-]*\.dll$' -or
        ([int]$packageInfo.revit -ge 2025 -and $file.Name -eq 'Kebimsky.deps.json')
    if (-not $allowedFile) { throw ('Archivo de payload no permitido: ' + $file.Name) }
    if ($file.Name -match '^RevitAPI(UI)?\.dll$') { throw 'El paquete no debe redistribuir las DLL de Autodesk.' }
    $record = @($packageInfo.files | Where-Object { $_.name -eq $file.Name })
    if ($record.Count -ne 1 -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $record[0].sha256) {
        throw ('Archivo ausente del inventario o dañado: ' + $file.Name)
    }
    $destination = Join-Path $versionRoot $file.Name
    if (Test-Path -LiteralPath $destination) {
        if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $record[0].sha256) {
            throw ('Ya existe esta versión con contenido diferente. Genere un paquete con otra versión: ' + $destination)
        }
    }
}
[xml]$manifest = Get-Content -LiteralPath (Join-Path $packagePath 'Kebimsky.addin') -Raw
$addin = $manifest.SelectSingleNode('/RevitAddIns/AddIn')
if ($manifest.SelectNodes('/RevitAddIns/AddIn').Count -ne 1 -or
    [string]$addin.GetAttribute('Type') -ne 'Application' -or
    [string]$addin.SelectSingleNode('Name').InnerText -ne 'Kebimsky' -or
    [string]$addin.SelectSingleNode('AddInId').InnerText -ne '39F68C95-83D0-4DDE-A845-9B75CE4A6143' -or
    [string]$addin.SelectSingleNode('FullClassName').InnerText -ne 'Kebimsky.Application') {
    throw 'El manifiesto no corresponde a Kebimsky.'
}
New-Item -ItemType Directory -Path $versionRoot -Force | Out-Null
New-Item -ItemType Directory -Path $addinRoot -Force | Out-Null
foreach ($file in $payloadFiles) {
    $destination = Join-Path $versionRoot $file.Name
    if (-not (Test-Path -LiteralPath $destination)) { Copy-Item -LiteralPath $file.FullName -Destination $destination }
}
# Register alongside the manifest, following the layout of the installed Revit add-ins.
# Check the actual installed files before replacing the registration.
foreach ($record in $packageInfo.files) {
    $installedFile = Join-Path $versionRoot $record.name
    if (-not [IO.File]::Exists($installedFile) -or
        (Get-FileHash -LiteralPath $installedFile -Algorithm SHA256).Hash -ne $record.sha256) {
        throw ('No se pudo verificar el archivo instalado: ' + $installedFile)
    }
}
$manifest.RevitAddIns.AddIn.Assembly = $relativeAssembly
$temporaryManifest = $manifestPath + '.new'
$xmlSettings = New-Object System.Xml.XmlWriterSettings
$xmlSettings.Encoding = New-Object System.Text.UTF8Encoding($false)
$xmlSettings.Indent = $true
$xmlWriter = [System.Xml.XmlWriter]::Create($temporaryManifest, $xmlSettings)
try { $manifest.Save($xmlWriter) } finally { $xmlWriter.Dispose() }
[xml]$savedManifest = [IO.File]::ReadAllText($temporaryManifest)
$savedAssembly = [IO.Path]::GetFullPath((Join-Path $addinRoot ([string]$savedManifest.RevitAddIns.AddIn.Assembly)))
if ($savedAssembly -ne [IO.Path]::GetFullPath((Join-Path $versionRoot 'Kebimsky.dll')) -or
    -not [IO.File]::Exists($savedAssembly)) { throw 'El manifiesto generado no resuelve la DLL instalada.' }
$legacyBackupPath = $null
try {
    if ($disableLegacyManifest) {
        $legacyBackupPath = $legacyManifestPath + '.' + (Get-Date -Format 'yyyyMMddHHmmss') + '.' + [Guid]::NewGuid().ToString('N') + '.backup'
        [IO.File]::Move($legacyManifestPath, $legacyBackupPath)
    }
    if (Test-Path -LiteralPath $manifestPath) {
        $backupPath = $manifestPath + '.' + (Get-Date -Format 'yyyyMMddHHmmss') + '.backup'
        [IO.File]::Replace($temporaryManifest, $manifestPath, $backupPath)
    } else { [IO.File]::Move($temporaryManifest, $manifestPath) }
} catch {
    if ($legacyBackupPath -and [IO.File]::Exists($legacyBackupPath) -and -not [IO.File]::Exists($legacyManifestPath)) {
        [IO.File]::Move($legacyBackupPath, $legacyManifestPath)
    }
    throw
}
if ($legacyBackupPath) { Write-Output ('Manifiesto anterior desactivado y respaldado: ' + $legacyBackupPath) }
Write-Output ('Instalado para Revit ' + $packageInfo.revit + ': ' + $manifestPath)
Write-Output 'Cargue el complemento al iniciar Revit. Si ya está abierto, guarde su trabajo y reinícielo.'
