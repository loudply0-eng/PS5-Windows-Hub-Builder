$ErrorActionPreference = 'Stop'

try {
    Add-Type -AssemblyName System.Windows.Forms
    $helper = Join-Path $PSScriptRoot 'Build-And-Run-Pkg.ps1'
    if (-not (Test-Path -LiteralPath $helper -PathType Leaf)) {
        throw "Build-And-Run-Pkg.ps1 is missing from: $PSScriptRoot"
    }

    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = 'Select a PS5 PKG / FPKG package for AnyPS5'
    $dialog.Filter = 'PS5 package files (*.pkg;*.fpkg)|*.pkg;*.fpkg|All files (*.*)|*.*'
    $dialog.Multiselect = $false
    $dialog.CheckFileExists = $true
    $dialog.CheckPathExists = $true

    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        exit 0
    }

    Write-Host "Starting AnyPS5 PKG conversion and autorun: $($dialog.FileName)"
    Push-Location $PSScriptRoot
    try {
        & $helper -PackagePath $dialog.FileName
        $code = $LASTEXITCODE
        if ($null -eq $code) { $code = 0 }
    }
    finally {
        Pop-Location
    }
    exit $code
}
catch {
    Write-Error $_
    try {
        [System.Windows.Forms.MessageBox]::Show(
            $_.Exception.Message,
            'PS5 Windows Hub - AnyPS5',
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        ) | Out-Null
    } catch {}
    exit 1
}
