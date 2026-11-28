[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$PackagePath
)

$ErrorActionPreference = "Stop"

function Resolve-PackagePath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = [System.Windows.Forms.OpenFileDialog]::new()
        $dialog.Title = "Select a PS5 PKG / FPKG"
        $dialog.Filter = "PS5 packages (*.pkg;*.fpkg)|*.pkg;*.fpkg|All files (*.*)|*.*"
        $dialog.Multiselect = $false
        if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
            return $null
        }
        $Path = $dialog.FileName
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Package file not found: $Path"
    }

    $resolved = (Resolve-Path -LiteralPath $Path).Path
    $extension = [System.IO.Path]::GetExtension($resolved).ToLowerInvariant()
    if ($extension -notin @(".pkg", ".fpkg")) {
        throw "Select a .pkg or .fpkg file."
    }
    return $resolved
}

try {
    $package = Resolve-PackagePath -Path $PackagePath
    if ($null -eq $package) {
        Write-Host "No package selected."
        exit 0
    }

    $converter = Join-Path $PSScriptRoot "pkg-to-anyps5.exe"
    $runtimeRoot = Join-Path $PSScriptRoot "AnyPS5-runtime"
    $relinker = Join-Path $runtimeRoot "core\relinker\relinker.exe"
    $systemLibraries = Join-Path $runtimeRoot "core\libs\libs"

    foreach ($required in @(
        $converter,
        $relinker,
        (Join-Path $systemLibraries "libc.prx"),
        (Join-Path $systemLibraries "libgcc_s_seh-1.dll"),
        (Join-Path $systemLibraries "libstdc++-6.dll"),
        (Join-Path $systemLibraries "libwinpthread-1.dll")
    )) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
            throw "The AnyPS5 Windows package is incomplete. Missing: $required"
        }
    }

    # The converter and the relinker are MinGW-built native executables.
    # They need the staged AnyPS5/MinGW DLLs on PATH before relinking starts.
    $env:PATH = "$systemLibraries;$env:PATH"

    $gameName = [System.IO.Path]::GetFileNameWithoutExtension($package)
    $safeName = [regex]::Replace($gameName, '[^A-Za-z0-9._-]', '_').Trim([char[]]@(' ', '.'))
    if ([string]::IsNullOrWhiteSpace($safeName)) { $safeName = "PS5-Game" }

    $gamesRoot = Join-Path $PSScriptRoot "Games"
    New-Item -ItemType Directory -Force -Path $gamesRoot | Out-Null
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $output = Join-Path $gamesRoot "$safeName-$stamp"

    Write-Host ""
    Write-Host "Package: $package"
    Write-Host "Output:  $output"
    Write-Host "Step 1/3: Reading package metadata..."
    $listing = & $converter $package --list
    if ($LASTEXITCODE -ne 0) {
        throw "The package reader rejected this input (exit code $LASTEXITCODE). Only supported, readable debug FIH/NAPS packages can be converted."
    }

    $cliArgs = @(
        $package,
        $output,
        "--relink", $runtimeRoot,
        "--windows",
        "--verbose"
    )

    # Add non-standard module roots only when they are actually present in the
    # package. The helper unwraps SELF/ELF files into source/ before relinking.
    foreach ($relative in @("Media/Plugins", "Media/Modules")) {
        $escaped = [regex]::Escape($relative)
        if ($listing -match "(?im)^\s*\d+\s+$escaped(?:/|\s|$)") {
            # The relinker resolves --module-dir relative to source/eboot.bin.
            $cliArgs += @("--module-dir", $relative)
        }
    }

    Write-Host "Step 2/3: Unpacking readable game files and generating app.exe..."
    & $converter @cliArgs
    if ($LASTEXITCODE -ne 0) {
        throw "AnyPS5 conversion failed (exit code $LASTEXITCODE). The package may contain unsupported encryption, SELF payloads or compression modes."
    }

    $app = Join-Path $output "app.exe"
    $sourceEboot = Join-Path $output "source\eboot.bin"
    $app0 = Join-Path $output "app0"
    $gameLibs = Join-Path $output "libs"
    if (-not (Test-Path -LiteralPath $sourceEboot -PathType Leaf)) {
        throw "The PKG converter did not produce source/eboot.bin."
    }
    if (-not (Test-Path -LiteralPath $app0 -PathType Container)) {
        throw "The PKG converter did not produce the app0 game-data directory."
    }
    if (-not (Test-Path -LiteralPath $app -PathType Leaf)) {
        throw "The relinker completed without producing app.exe."
    }
    New-Item -ItemType Directory -Force -Path $gameLibs | Out-Null

    # pkg-to-anyps5 copies PRX files during --relink. Copy the complete built
    # library directory afterwards so Windows support DLLs (mimalloc and the
    # MinGW runtime) sit beside the title's PRX libraries as required.
    Get-ChildItem -LiteralPath $systemLibraries -File -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $gameLibs -Force
    }

    Write-Host "Step 3/3: Starting converted Windows executable..."
    Write-Host "Game files remain in: $output"
    $env:PATH = "$gameLibs;$env:PATH"
    $process = Start-Process -FilePath $app -WorkingDirectory $output -PassThru -Wait
    exit $process.ExitCode
}
catch {
    Write-Host "ERROR: $_" -ForegroundColor Red
    exit 1
}
