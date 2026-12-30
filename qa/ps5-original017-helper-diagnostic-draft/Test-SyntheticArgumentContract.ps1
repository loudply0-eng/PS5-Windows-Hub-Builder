#requires -Version 7
# Synthetic process contract fixture only. No production helper, app, or external service.
# Baseline commit 7e47af707043508d32b9e36dd18b4320976ff700
# Harness blob 4739dcf695cb51332f29414b8305881fd31dc011
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('ps5 diagnostic fixture '+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$child=Join-Path $root 'fake child.ps1'
$script=@'
param([string]$InstallDir,[string]$PayloadDir,[string]$ParentPid,[string]$Mode)
if($InstallDir -cne 'C:\Synthetic Install' -or $PayloadDir -cne 'C:\Synthetic Payload' -or $ParentPid -cne '1234'){exit 91}
if($Mode -ceq 'success'){exit 0}
if($Mode -ceq 'nonzero'){exit 17}
if($Mode -ceq 'timeout'){Start-Sleep -Seconds 30;exit 0}
exit 92
'@
$pwsh=Join-Path $PSHOME 'pwsh.exe'
if(!(Test-Path -LiteralPath $pwsh -PathType Leaf)){throw 'WINDOWS_PWSH7_REQUIRED'}
$proc=$null
function Assert($condition,[string]$name){if(!$condition){throw $name};Write-Host ('PASS '+$name)}
try{
    [IO.File]::WriteAllText($child,$script,[Text.UTF8Encoding]::new($false))
    foreach($mode in @('success','nonzero','timeout')){
        $psi=[Diagnostics.ProcessStartInfo]::new()
        $psi.FileName=$pwsh
        $psi.WorkingDirectory=$root
        $psi.UseShellExecute=$false
        $psi.CreateNoWindow=$true
        foreach($value in @('-NoLogo','-NoProfile','-NonInteractive','-File',$child,'-InstallDir','C:\Synthetic Install','-PayloadDir','C:\Synthetic Payload','-ParentPid','1234','-Mode',$mode)){
            $psi.ArgumentList.Add([string]$value)
        }
        $proc=[Diagnostics.Process]::Start($psi)
        Assert ($null -ne $proc) ('typed launch '+$mode)
        if($mode -ceq 'timeout'){
            Assert (!$proc.WaitForExit(1000)) 'bounded wait refuses timeout'
            # Kill only this inert synthetic child, never a real updater.
            if(!$proc.HasExited){$proc.Kill()}
            Assert ($proc.WaitForExit(5000)) 'owned synthetic timeout disposed'
        }else{
            Assert ($proc.WaitForExit(10000)) ('bounded exit '+$mode)
            $expected=if($mode -ceq 'success'){0}else{17}
            Assert ($proc.ExitCode -eq $expected) ('preserved args with spaces and exit '+$mode)
        }
        $proc.Dispose()
        $proc=$null
    }
    Write-Host 'SYNTHETIC_ONLY_NO_REAL_HELPER_OR_SIGNER'
}finally{
    if($null -ne $proc){
        if(!$proc.HasExited){$proc.Kill();$null=$proc.WaitForExit(5000)}
        $proc.Dispose()
    }
    # Cleanup exact files only; no recursive deletion.
    if(Test-Path -LiteralPath $child){Remove-Item -LiteralPath $child -ErrorAction Stop}
    if(Test-Path -LiteralPath $root){Remove-Item -LiteralPath $root -ErrorAction Stop}
}
