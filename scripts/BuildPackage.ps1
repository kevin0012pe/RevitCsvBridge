param(
    [string]$Version = '0.1.0-preview.9',
    [string]$MsiVersion,
    [ValidateSet(2023, 2025, 2027)][int]$RevitVersion = 2023,
    [string]$RevitInstallPath
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') { throw 'Versión no válida.' }
if (-not $MsiVersion) {
    if ($Version -match '-') {
        throw 'Las versiones preview requieren -MsiVersion numerica y creciente, por ejemplo: -Version 0.1.0-preview.9 -MsiVersion 0.1.9.'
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
$revitSuffix = if ($RevitVersion -eq 2023) { '' } else { '-Revit' + $RevitVersion }
$configuration = 'Release.R' + ($RevitVersion - 2000)
$testFramework = switch ($RevitVersion) { 2023 { 'net48' } 2025 { 'net8.0' } 2027 { 'net10.0' } }
$lockFileName = if ($RevitVersion -eq 2023) { 'packages.lock.json' } else { 'packages.R' + ($RevitVersion - 2000) + '.lock.json' }
$lockFramework = switch ($RevitVersion) { 2023 { '.NETFramework,Version=v4.8' } 2025 { 'net8.0-windows7.0' } 2027 { 'net10.0-windows7.0' } }
$packageRoot = Join-Path $projectRoot ('artifacts\packages\Kebimsky-' + $Version + $revitSuffix)
$zipPath = $packageRoot + '.zip'
$msiPath = Join-Path $projectRoot ('artifacts\installers\Kebimsky-' + $Version + $revitSuffix + '-SingleUser.msi')
if ((Test-Path -LiteralPath $packageRoot) -or (Test-Path -LiteralPath $zipPath) -or (Test-Path -LiteralPath $msiPath)) {
    throw 'Ya existe ese paquete. Use otra versión; no se sobrescriben entregas anteriores.'
}
$addinProject = Join-Path $projectRoot 'src\Kebimsky\Kebimsky.csproj'
$revitBuildArguments = @()
if ($RevitInstallPath) { $revitBuildArguments += '-p:RevitInstallPath=' + $RevitInstallPath }
# Restore the selected framework before cleaning when switching between Revit versions.
& dotnet restore $addinProject ('-p:Configuration=' + $configuration) -p:DeployAddin=false -p:RestoreLockedMode=true ('-p:Version=' + $Version) @revitBuildArguments --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló la restauración de dependencias para la versión de Revit seleccionada.' }
# Remove stale copy-local dependencies before collecting a new release payload.
& dotnet clean $addinProject -c $configuration -p:DeployAddin=false @revitBuildArguments --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló la limpieza de la compilación anterior.' }
# Packages omit debug symbols and the machine-specific PDB paths inside their DLLs.
& dotnet build $addinProject -c $configuration --no-restore -p:DeployAddin=false -p:RestoreLockedMode=true -p:DebugType=None -p:DebugSymbols=false ('-p:Version=' + $Version) @revitBuildArguments --nologo
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación.' }
& dotnet run --project (Join-Path $projectRoot 'tests\RevitCsvBridge.Core.Tests\RevitCsvBridge.Core.Tests.csproj') -c Release -f $testFramework --nologo
if ($LASTEXITCODE -ne 0) { throw 'Fallaron las pruebas del núcleo.' }
& dotnet run --project (Join-Path $projectRoot 'tools\UiSmoke\UiSmoke.csproj') -c Release ('-p:RevitVersion=' + $RevitVersion) -- (Join-Path $projectRoot ('artifacts\ui-check\Revit' + $RevitVersion))
if ($LASTEXITCODE -ne 0) { throw 'Falló la comprobación de interfaz.' }
& dotnet run --project (Join-Path $projectRoot 'tools\ElementToolsUiSmoke\ElementToolsUiSmoke.csproj') -c Release -- (Join-Path $projectRoot ('artifacts\element-tools-ui\Revit' + $RevitVersion))
if ($LASTEXITCODE -ne 0) { throw 'Falló la comprobación de las herramientas de elementos y membretes.' }

$outputPath = Join-Path $projectRoot ('src\Kebimsky\bin\' + $configuration)
if ($RevitVersion -eq 2025) {
    $apiDirectory = if ($RevitInstallPath) { $RevitInstallPath } else { Join-Path $env:ProgramFiles 'Autodesk\Revit 2025' }
    & dotnet run --project (Join-Path $projectRoot 'tools\WpfLoadSmoke\WpfLoadSmoke.csproj') -c Release -- $outputPath $apiDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Falló la carga de la interfaz con dos instancias de Kebimsky.dll.' }
}
$payloadFiles = @(Get-ChildItem -LiteralPath $outputPath -Filter '*.dll' -File |
    Where-Object { $_.Name -ne 'RevitCsvBridge.dll' })
if (-not @($payloadFiles | Where-Object { $_.Name -eq 'Kebimsky.dll' }).Count) {
    throw 'Falta Kebimsky.dll en la salida de la compilación.'
}
if ($RevitVersion -ge 2025) {
    $depsPath = Join-Path $outputPath 'Kebimsky.deps.json'
    if (-not [IO.File]::Exists($depsPath)) { throw 'Falta Kebimsky.deps.json para resolver las dependencias de .NET.' }
    $payloadFiles += Get-Item -LiteralPath $depsPath
}
$payloadPath = Join-Path $packageRoot 'payload'
$licensePath = Join-Path $packageRoot 'licenses'
New-Item -ItemType Directory -Path $payloadPath -Force | Out-Null
New-Item -ItemType Directory -Path $licensePath -Force | Out-Null
foreach ($file in $payloadFiles) {
    if ($file.Name -match '^RevitAPI(UI)?\.dll$') { throw 'No se permite distribuir DLL de Autodesk.' }
    if ($file.Name -eq 'Nice3point.Revit.Extensions.dll') { throw 'No se permite distribuir la dependencia retirada que entra en conflicto con RevitLookup.' }
    Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $payloadPath $file.Name)
}
foreach ($name in @('README.md', 'TESTING.md', 'ELEMENTOS.md', 'MEMBRETES.md', 'LICENSE-TEMPLATE.md')) {
    Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination (Join-Path $packageRoot $name)
}
Copy-Item -LiteralPath (Join-Path $projectRoot 'configs') -Destination (Join-Path $packageRoot 'configs') -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install.ps1') -Destination (Join-Path $packageRoot 'Install.ps1')
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\Kebimsky\Kebimsky.addin') -Destination (Join-Path $packageRoot 'Kebimsky.addin')
Copy-Item -LiteralPath (Join-Path $projectRoot ('src\Kebimsky\' + $lockFileName)) -Destination (Join-Path $packageRoot 'packages.lock.json')

$dependencyLock = Get-Content -LiteralPath (Join-Path $packageRoot 'packages.lock.json') -Raw | ConvertFrom-Json
$packageCache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$notices = @('# Dependencias de terceros', '', 'Se incluyen los avisos disponibles en los paquetes NuGet y sus metadatos de licencia. Las DLL de Autodesk se resuelven desde la instalación de Revit y no se redistribuyen.', '')
$frameworkDependencies = $dependencyLock.dependencies.PSObject.Properties[$lockFramework]
if ($null -eq $frameworkDependencies) { throw ('El archivo de bloqueo no contiene el framework esperado: ' + $lockFramework) }
foreach ($dependency in $frameworkDependencies.Value.PSObject.Properties) {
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
[ordered]@{ name = 'Kebimsky'; version = $Version; revit = $RevitVersion; files = $inventory } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $packageRoot 'package.json') -Encoding UTF8
& (Join-Path $PSScriptRoot 'BuildMsi.ps1') -PackageRoot $packageRoot -MsiVersion $MsiVersion
Compress-Archive -LiteralPath $packageRoot -DestinationPath $zipPath -CompressionLevel Optimal
Write-Output ('Paquete: ' + $packageRoot)
Write-Output ('ZIP: ' + $zipPath)
