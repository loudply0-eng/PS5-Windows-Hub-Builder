[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$CipherPath,[Parameter(Mandatory=$true)][string]$CipherSha)
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if($env:GITHUB_ACTIONS -cne 'true' -or $env:PS5_QA_RUNNER_ENV -cne 'github-hosted' -or $env:GITHUB_REPOSITORY_ID -cne '1469726932' -or $env:GITHUB_REPOSITORY_OWNER_ID -cne '277810005' -or $env:GITHUB_ACTOR_ID -cne '277810005' -or $env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REF_PROTECTED -cne 'true' -or $env:GITHUB_RUN_ATTEMPT -cne '1' -or $env:GITHUB_SHA -cne $env:PS5_QA_EXPECTED_COMMIT){throw 'RUNNER_GATE'}
$pins=@(
 @('PS5-Windows-Hub-0.1.6.zip',85097689,'4dfe10e04c87ee96e613df3c691ed57269547e2f6b2f5289a6a56a88474de22c'),
 @('manifest.json',379,'bb820902c17802b5373c2dbd91cb3f4a923330d180de891b1d1fe8cf9caf02d0'),
 @('manifest.sig.base64',96,'0871569c9ac977c55e412d2ba5ac6f8321a5a975b32b858bfd707008d90d3e58'),
 @('PS5WindowsHub.Updater.exe',161735760,'5dfd06b338debfa6e637a5052491c526d30218d000740c73fd6398f930562607'),
 @('PS5-Windows-Hub-0.1.7.zip',66235040,'5685426e8f56db80dd4c5a0f3da78db710f9d35774c30fc31ed50f63a7ec9403'),
 @('candidate-manifest.json',525,'b6b21b241462c7d54ac11897245c1246b0d28830724914f8e3dd88bd1e04a2f7'),
 @('candidate-manifest.sig.base64',97,'9730cf08bbc608de47c0a5bdd95b765b367546b94f265ecdb7d0ccd45ebee7c8'),
 @('relinker.exe',5717397,'2010f7a1604112b3a9113eb83350a8719ba0ae185e1c0d6c55c7105f73911bb8')
)
$magic=[Text.Encoding]::ASCII.GetBytes('PS5QA017-AESGCM-v2'+[char]10)
$size=$magic.Length;foreach($p in $pins){$size += [int64]$p[1]+28}
$f=Get-Item -LiteralPath $CipherPath -Force
if($f.PSIsContainer -or ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $f.Length -ne $size -or $CipherSha -cnotmatch '^[0-9a-f]{64}$' -or (Get-FileHash -LiteralPath $CipherPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $CipherSha){throw 'CIPHERTEXT_PIN'}
if(Test-Path -LiteralPath 'C:\QaInputs'){throw 'INPUT_ROOT_EXISTS'}
$key=[Convert]::FromBase64String($env:QA_AES_KEY)
if($key.Length -ne 32 -or [Convert]::ToBase64String($key) -cne $env:QA_AES_KEY){throw 'TRANSPORT_KEY_INVALID'}
Remove-Item Env:QA_AES_KEY -ErrorAction Stop
$fs=[IO.File]::OpenRead($CipherPath)
$aes=[Security.Cryptography.AesGcm]::new($key,16)
try{
 $header=New-Object byte[] $magic.Length;$fs.ReadExactly($header)
 if([Text.Encoding]::ASCII.GetString($header) -cne [Text.Encoding]::ASCII.GetString($magic)){throw 'BAD_CONTAINER_MAGIC'}
 New-Item -ItemType Directory -Path 'C:\QaInputs' | Out-Null
 foreach($p in $pins){
  $n=New-Object byte[] 12;$c=New-Object byte[] ([int]$p[1]);$t=New-Object byte[] 16;$plain=New-Object byte[] ([int]$p[1])
  $fs.ReadExactly($n);$fs.ReadExactly($c);$fs.ReadExactly($t)
  $aad=[Text.Encoding]::ASCII.GetBytes(('PS5QA017-AESGCM-v2|'+$p[0]+'|'+$p[1]+'|'+$p[2]))
  $aes.Decrypt($n,$c,$t,$plain,$aad)
  try{
   if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($plain)).ToLowerInvariant() -cne $p[2]){throw 'PLAINTEXT_PIN'}
   $out=[IO.File]::Open((Join-Path 'C:\QaInputs' $p[0]),[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);try{$out.Write($plain,0,$plain.Length);$out.Flush($true)}finally{$out.Dispose()}
  }finally{[Array]::Clear($plain,0,$plain.Length)}
 }
 if($fs.Position -ne $fs.Length){throw 'TRAILING_CIPHERTEXT'}
 Write-Host 'EXACT_EIGHT_SIGNED_BASELINE_CANDIDATE_HELPER_HEALTH_INPUTS_DECRYPTED_PIN_VERIFIED'
}finally{$aes.Dispose();$fs.Dispose();[Array]::Clear($key,0,$key.Length)}