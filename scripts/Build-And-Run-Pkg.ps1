[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$PackagePath,

    [Parameter(Position = 1)]
    [string]$OutputPath,

    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$package = (Resolve-Path -LiteralPath $PackagePath).Path
if (-not (Test-Path -LiteralPath $package -PathType Leaf)) {
    throw "PKG/FPKG file was not found: $PackagePath"
}

$extension = [System.IO.Path]::GetExtension($package).ToLowerInvariant()
if ($extension -notin @('.pkg', '.fpkg')) {
    throw "Expected a .pkg or .fpkg file, got: $extension"
}

$runtimeDirectory = $PSScriptRoot
$relinker = Join-Path $runtimeDirectory 'relinker.exe'
$provider = Join-Path $runtimeDirectory 'ABRJPackageProvider.dll'
$kraken = Join-Path $runtimeDirectory 'ABRJKrakenDecoder.dll'

foreach ($required in @($relinker, $provider, $kraken)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Required runtime component is missing: $required"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $directory = [System.IO.Path]::GetDirectoryName($package)
    $baseName = [System.IO.Path]::GetFileNameWithoutExtension($package)
    $OutputPath = Join-Path $directory ($baseName + '-AnyPS5.exe')
} else {
    $OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
}

if (Test-Path -LiteralPath $OutputPath) {
    if (-not $Force) {
        throw "Output already exists. Choose another path or use -Force: $OutputPath"
    }
    Remove-Item -LiteralPath $OutputPath -Force
}

Write-Host "Input package: $package"
Write-Host "Output executable: $OutputPath"
Write-Host "Reading eboot.bin and supported ELF modules directly from the original package."
Write-Host "Encrypted SELF/fSELF, retail PFS and unsupported Kraken entropy modes are not supported."

$arguments = @(
    '--windows',
    '--autorun',
    '--app0-pkg', $package,
    $OutputPath
)

& $relinker @arguments
$exitCode = $LASTEXITCODE
if ($exitCode -ne 0) {
    throw "AnyPS5 Relinker failed with exit code $exitCode."
}
