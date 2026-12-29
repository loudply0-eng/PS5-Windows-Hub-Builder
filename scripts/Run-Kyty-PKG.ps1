$ErrorActionPreference = 'Stop'

try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing

    $emulator = Join-Path $PSScriptRoot 'kyty_emulator.exe'
    if (-not (Test-Path -LiteralPath $emulator -PathType Leaf)) {
        throw "kyty_emulator.exe is missing from: $PSScriptRoot"
    }

    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = 'Select a PS5 PKG / FPKG game package'
    $dialog.Filter = 'PS5 package files (*.pkg;*.fpkg)|*.pkg;*.fpkg|All files (*.*)|*.*'
    $dialog.Multiselect = $false
    $dialog.CheckFileExists = $true
    $dialog.CheckPathExists = $true

    if ($dialog.ShowDialog() -ne [System.Windows.Forms.DialogResult]::OK) {
        exit 0
    }

    Write-Host "Starting KytyPS5 with: $($dialog.FileName)"
    Push-Location $PSScriptRoot
    try {
        & $emulator --game $dialog.FileName
        $code = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($code -ne 0) {
        [System.Windows.Forms.MessageBox]::Show(
            "KytyPS5 returned exit code $code. Review the console output for the package error.",
            'PS5 Windows Hub - KytyPS5',
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Warning
        ) | Out-Null
    }
    exit $code
}
catch {
    Write-Error $_
    try {
        [System.Windows.Forms.MessageBox]::Show(
            $_.Exception.Message,
            'PS5 Windows Hub - KytyPS5',
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        ) | Out-Null
    } catch {}
    exit 1
}
