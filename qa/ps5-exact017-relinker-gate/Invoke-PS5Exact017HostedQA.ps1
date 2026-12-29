[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$HarnessPath,[Parameter(Mandatory=$true)][string]$HarnessSha)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if($env:GITHUB_ACTIONS -cne 'true' -or $env:PS5_QA_RUNNER_ENV -cne 'github-hosted' -or $env:GITHUB_REPOSITORY_ID -cne '1469726932' -or $env:GITHUB_REPOSITORY_OWNER_ID -cne '277810005' -or $env:GITHUB_ACTOR_ID -cne '277810005' -or $env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REF_PROTECTED -cne 'true' -or $env:GITHUB_RUN_ATTEMPT -cne '1' -or $env:GITHUB_SHA -cne $env:PS5_QA_EXPECTED_COMMIT -or $env:GITHUB_RUN_ID -cnotmatch '^[0-9]+$'){throw 'EXACT_HOSTED_GATE'}
if($env:QA_AES_KEY -or $env:QA_GH_TOKEN -or $env:GITHUB_TOKEN -or $env:GH_TOKEN){throw 'TRANSPORT_CREDENTIAL_REACHED_APP_STAGE'}
if($HarnessSha -cnotmatch '^[0-9a-f]{64}$' -or (Get-FileHash -LiteralPath $HarnessPath).Hash.ToLowerInvariant() -cne $HarnessSha){throw 'HARNESS_PIN'}
$paths=@('C:\QaApply\OriginalApp\PS5-Windows-Hub.exe','C:\QaApply\OriginalApp\PS5WindowsHub.Updater.exe',(Join-Path $env:LOCALAPPDATA 'PS5WindowsHub\Updater\PS5WindowsHub.Updater.exe'),'C:\QaApply\OriginalApp\relinker.exe')
$profiles=@(Get-NetFirewallProfile -PolicyStore ActiveStore -ErrorAction Stop)
if($profiles.Count -ne 3 -or @($profiles|Where-Object {$_.Enabled -ne 'True'}).Count){throw 'FIREWALL_NOT_ENABLED_ALL_PROFILES'}
$names=@()
try {
 for($i=0;$i -lt $paths.Count;$i++){
  foreach($direction in @('Inbound','Outbound')){
   $name='PS5Exact017QA-'+$env:GITHUB_RUN_ID+'-'+$i+'-'+$direction
   if(Get-NetFirewallRule -Name $name -ErrorAction SilentlyContinue){throw 'RULE_ALREADY_EXISTS'}
   $null=New-NetFirewallRule -Name $name -DisplayName $name -Direction $direction -Action Block -Program $paths[$i] -Profile Any -Enabled True -ErrorAction Stop
   $names += $name
  }
 }
 for($i=0;$i -lt $paths.Count;$i++){
  foreach($direction in @('Inbound','Outbound')){
   $n='PS5Exact017QA-'+$env:GITHUB_RUN_ID+'-'+$i+'-'+$direction
   $r=Get-NetFirewallRule -PolicyStore ActiveStore -Name $n -ErrorAction Stop
   $f=Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $r -ErrorAction Stop
   if(@($r).Count -ne 1 -or @($f).Count -ne 1 -or $r.Enabled -ne 'True' -or $r.Action -ne 'Block' -or $r.Direction -ne $direction -or $r.Profile -ne 'Any' -or $f.Program -ine $paths[$i]){throw 'FIREWALL_RULE_READBACK'}
  }
 }
 Write-Host 'HOSTED_EXACT_BINARY_NETWORK_BLOCKS_VERIFIED_BEFORE_START'
 # One actual apply; the runner itself authenticates exact old/new manifests and stock updater first.
 $result=@(& $HarnessPath -Mode Apply -ConfirmLocalApply 'PS5-HOSTED-APPLY-EXACT-0.1.7')
 $receipt=($result -join [Environment]::NewLine)|ConvertFrom-Json
 if($receipt.marker -cne 'ORIGINAL_HELPER_HOSTED_APPLY_PASS_NO_PUBLICATION_NO_GAME' -or !$receipt.helper_exit0 -or !$receipt.actual_restart_observed -or !$receipt.candidate_017_members_exact -or !$receipt.synthetic_state_byte_exact -or !$receipt.synthetic_preferences_byte_exact -or !$receipt.synthetic_canaries_6_exact -or !$receipt.original_helper_preserved -or !$receipt.original_relinker_preserved -or !$receipt.actual_diagnostic_modal_both_tabs_controls -or !$receipt.per_binary_inbound_outbound_firewall_verified -or $receipt.game_executed -or $receipt.actual_feed_discovery_tested -or $receipt.production_ready){throw 'HOSTED_ACTUAL_APPLY_RECEIPT'}
 Write-Host 'ORIGINAL_HELPER_HOSTED_APPLY_PASS_NO_PUBLICATION_NO_GAME'
 Write-Host 'ACTUAL_STOCK_016_TO_017_RESTART_AND_DATA_CANARIES_PRESERVED'
}finally{
 # Before removing network blocks, stop only known exact app/helper processes in this disposable hosted runner.
 foreach($proc in @(Get-Process -Name 'PS5-Windows-Hub','PS5WindowsHub.Updater','relinker' -ErrorAction SilentlyContinue)){
  try { if($proc.Path -in $paths -and !$proc.HasExited){$null=$proc.CloseMainWindow();if(!$proc.WaitForExit(5000)){ $again=Get-Process -Id $proc.Id -ErrorAction SilentlyContinue;if($again -and $again.Path -in $paths){Stop-Process -Id $again.Id -Force -ErrorAction Stop}}} }catch{Write-Host 'OWNED_PROCESS_STOP_NOT_CONFIRMED_FIREWALL_RETAINED';throw}
 }
 foreach($proc in @(Get-Process -Name 'PS5-Windows-Hub','PS5WindowsHub.Updater','relinker' -ErrorAction SilentlyContinue)){if($proc.Path -in $paths -and !$proc.HasExited){throw 'OWNED_PROCESS_REMAINS_FIREWALL_RETAINED'}}
 foreach($name in $names){Remove-NetFirewallRule -Name $name -ErrorAction Stop}
 Write-Host 'HOSTED_FIREWALL_RULES_REMOVED_AFTER_OWNED_PROCESS_EXIT'
}