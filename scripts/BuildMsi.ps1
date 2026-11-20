param(
    [Parameter(Mandatory = $true)][string]$PackageRoot,
    [Parameter(Mandatory = $true)][string]$MsiVersion,
    [string]$OutputDirectory,
    [string]$Revit2025PackageRoot
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$packagePath = (Resolve-Path -LiteralPath $PackageRoot).Path
$packageInfo = Get-Content -LiteralPath (Join-Path $packagePath 'package.json') -Raw | ConvertFrom-Json
if ($packageInfo.name -ne 'Kebimsky' -or [string]$packageInfo.revit -notin @('2023', '2025', '2027') -or
    $packageInfo.version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') {
    throw 'El paquete no corresponde a una version valida de Kebimsky para Revit 2023, 2025 o 2027.'
}
$revitYear = [int]$packageInfo.revit
$revit2025Path = $null
if ($Revit2025PackageRoot) {
    if ($revitYear -ne 2023) { throw 'En el MSI combinado, PackageRoot debe corresponder a Revit 2023.' }
    $revit2025Path = (Resolve-Path -LiteralPath $Revit2025PackageRoot).Path
    $revit2025Info = Get-Content -LiteralPath (Join-Path $revit2025Path 'package.json') -Raw | ConvertFrom-Json
    if ($revit2025Info.name -cne 'Kebimsky' -or [string]$revit2025Info.revit -ne '2025' -or
        $revit2025Info.version -cne $packageInfo.version) {
        throw 'Revit2025PackageRoot debe contener el paquete para Revit 2025 de la misma versión de Kebimsky que PackageRoot.'
    }
}
if ($MsiVersion -notmatch '^(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,2})\.(0|[1-9]\d{0,4})$') {
    throw 'MsiVersion debe tener tres numeros: mayor.menor.compilacion, por ejemplo 0.1.7.'
}
$numericVersion = [version]$MsiVersion
if ($numericVersion.Major -gt 255 -or $numericVersion.Minor -gt 255 -or $numericVersion.Build -gt 65535) {
    throw 'MsiVersion excede los limites de Windows Installer (255.255.65535).'
}
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $projectRoot 'artifacts\installers' }
$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
$revitSuffix = if ($revit2025Path) { '-Revit2023-2025' } elseif ($revitYear -eq 2023) { '' } else { '-Revit' + $revitYear }
$msiPath = Join-Path $outputPath ('Kebimsky-' + $packageInfo.version + $revitSuffix + '-SingleUser.msi')
if (Test-Path -LiteralPath $msiPath) {
    throw ('Ya existe ese MSI; no se sobrescriben entregas anteriores: ' + $msiPath)
}
$installerProject = Join-Path $projectRoot 'installer\Kebimsky.Installer.csproj'
& dotnet tool restore --tool-manifest (Join-Path $projectRoot 'installer\.config\dotnet-tools.json')
if ($LASTEXITCODE -ne 0) { throw 'Fallo la restauracion local de las herramientas WiX.' }
& dotnet build $installerProject -c Release -p:RestoreLockedMode=true --nologo
if ($LASTEXITCODE -ne 0) { throw 'Fallo la compilacion del generador MSI.' }
$generatorArguments = @('--package', $packagePath, '--output', $msiPath, '--msi-version', $MsiVersion)
$verificationArguments = @{ MsiPath = $msiPath; PackageRoot = $packagePath; MsiVersion = $MsiVersion }
if ($revit2025Path) {
    $generatorArguments += '--revit2025-package', $revit2025Path
    $verificationArguments.Revit2025PackageRoot = $revit2025Path
}
& dotnet run --project $installerProject -c Release --no-build -- @generatorArguments
if ($LASTEXITCODE -ne 0) { throw 'Fallo la generacion del MSI.' }
if (-not (Test-Path -LiteralPath $msiPath)) { throw 'El generador no produjo el MSI esperado.' }
& (Join-Path $PSScriptRoot 'Test-Msi.ps1') @verificationArguments
[ordered]@{
    name = 'Kebimsky'
    version = $packageInfo.version
    msiVersion = $MsiVersion
    revit = if ($revit2025Path) { @(2023, 2025) } else { $revitYear }
    scope = 'perUser'
    file = [IO.Path]::GetFileName($msiPath)
    sha256 = (Get-FileHash -LiteralPath $msiPath -Algorithm SHA256).Hash
} | ConvertTo-Json | Set-Content -LiteralPath ($msiPath + '.json') -Encoding UTF8
Write-Output ('MSI para el usuario actual: ' + $msiPath)
