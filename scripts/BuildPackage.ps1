param(
    [string]$Version = '0.1.0-preview.7',
    [string]$MsiVersion
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') { throw 'Versión no válida.' }
if (-not $MsiVersion) {
    if ($Version -match '-') {
        throw 'Las versiones preview requieren -MsiVersion numerica y creciente, por ejemplo: -Version 0.1.0-preview.7 -MsiVersion 0.1.7.'
    }
    $MsiVersion = $Version
}
if ($MsiVersion -notmatch '^(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,4})$') {
    throw 'MsiVersion debe tener tres numeros, por ejemplo 0.1.7.'
}
$numericVersion = [version]$MsiVersion
if ($numericVersion.Major -gt 255 -or $numericVersion.Minor -gt 255 -or $numericVersion.Build -gt 65535) {
    throw 'MsiVersion excede los limites de Windows Installer (255.255.65535).'
}
$projectRoot = Split-Path -Parent $PSScriptRoot
$packageRoot = Join-Path $projectRoot ('artifacts\packages\RevitCsvBridge-' + $Version)
$zipPath = $packageRoot + '.zip'
$msiPath = Join-Path $projectRoot ('artifacts\installers\RevitCsvBridge-' + $Version + '-SingleUser.msi')
if ((Test-Path -LiteralPath $packageRoot) -or (Test-Path -LiteralPath $zipPath) -or (Test-Path -LiteralPath $msiPath)) {
    throw 'Ya existe ese paquete. Use otra versión; no se sobrescriben entregas anteriores.'
}
$addinProject = Join-Path $projectRoot 'src\RevitCsvBridge\RevitCsvBridge.csproj'
# Remove stale copy-local dependencies before collecting a new release payload.
& dotnet clean $addinProject -c Release.R23 -p:DeployAddin=false --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló la limpieza de la compilación anterior.' }
& dotnet build $addinProject -c Release.R23 -p:DeployAddin=false -p:RestoreLockedMode=true ('-p:Version=' + $Version) --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación.' }
& dotnet run --project (Join-Path $projectRoot 'tests\RevitCsvBridge.Core.Tests\RevitCsvBridge.Core.Tests.csproj') -c Release -f net48 --nologo
if ($LASTEXITCODE -ne 0) { throw 'Fallaron las pruebas del núcleo.' }
& dotnet run --project (Join-Path $projectRoot 'tools\UiSmoke\UiSmoke.csproj') -c Release -- (Join-Path $projectRoot 'artifacts\ui-check')
if ($LASTEXITCODE -ne 0) { throw 'Falló la comprobación de interfaz.' }

$payloadPath = Join-Path $packageRoot 'payload'
$licensePath = Join-Path $packageRoot 'licenses'
New-Item -ItemType Directory -Path $payloadPath -Force | Out-Null
New-Item -ItemType Directory -Path $licensePath -Force | Out-Null
$outputPath = Join-Path $projectRoot 'src\RevitCsvBridge\bin\Release.R23'
foreach ($file in Get-ChildItem -LiteralPath $outputPath -Filter '*.dll' -File) {
    if ($file.Name -match '^RevitAPI(UI)?\.dll$') { throw 'No se permite distribuir DLL de Autodesk.' }
    if ($file.Name -eq 'Nice3point.Revit.Extensions.dll') { throw 'No se permite distribuir la dependencia retirada que entra en conflicto con RevitLookup.' }
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $payloadPath $file.Name)
}
foreach ($name in @('README.md', 'TESTING.md', 'LICENSE-TEMPLATE.md')) {
    Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination (Join-Path $packageRoot $name)
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install.ps1') -Destination (Join-Path $packageRoot 'Install.ps1')
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\RevitCsvBridge\RevitCsvBridge.addin') -Destination (Join-Path $packageRoot 'RevitCsvBridge.addin')
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\RevitCsvBridge\packages.lock.json') -Destination (Join-Path $packageRoot 'packages.lock.json')

$dependencyLock = Get-Content -LiteralPath (Join-Path $packageRoot 'packages.lock.json') -Raw | ConvertFrom-Json
$packageCache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$notices = @('# Dependencias de terceros', '', 'Se incluyen los avisos disponibles en los paquetes NuGet y sus metadatos de licencia. Las DLL de Autodesk se resuelven desde la instalación de Revit y no se redistribuyen.', '')
foreach ($dependency in $dependencyLock.dependencies.'.NETFramework,Version=v4.8'.PSObject.Properties) {
    if ($dependency.Value.type -eq 'Project') { continue }
    $dependencyPath = Join-Path $packageCache ($dependency.Name.ToLowerInvariant() + '\' + $dependency.Value.resolved)
    $dependencyLicensePath = Join-Path $licensePath ($dependency.Name + '-' + $dependency.Value.resolved)
    New-Item -ItemType Directory -Path $dependencyLicensePath -Force | Out-Null
    foreach ($notice in Get-ChildItem -LiteralPath $dependencyPath -File | Where-Object { $_.Name -match 'license|notice|copying|\.nuspec$' }) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $dependencyLicensePath $notice.Name)
    }
    $notices += '- ' + $dependency.Name + ' ' + $dependency.Value.resolved + ': véase licenses/' + $dependency.Name + '-' + $dependency.Value.resolved + '/.'
}
$notices | Set-Content -LiteralPath (Join-Path $packageRoot 'THIRD-PARTY-NOTICES.md') -Encoding UTF8
$inventory = @(Get-ChildItem -LiteralPath $payloadPath -File | Sort-Object Name | ForEach-Object {
    [ordered]@{ name = $_.Name; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
[ordered]@{ name = 'RevitCsvBridge'; version = $Version; revit = 2023; files = $inventory } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $packageRoot 'package.json') -Encoding UTF8
& (Join-Path $PSScriptRoot 'BuildMsi.ps1') -PackageRoot $packageRoot -MsiVersion $MsiVersion
Compress-Archive -LiteralPath $packageRoot -DestinationPath $zipPath -CompressionLevel Optimal
Write-Output ('Paquete: ' + $packageRoot)
Write-Output ('ZIP: ' + $zipPath)
