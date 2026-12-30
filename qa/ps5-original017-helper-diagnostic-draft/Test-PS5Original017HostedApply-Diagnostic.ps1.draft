# Distinct disposable GitHub-hosted Windows QA entrypoint. Original WSB source remains unchanged. Exact app/helper path firewall blocks, no key/signing/publish/game execution.
# Default AuthenticateOnly does not launch anything. Apply needs an explicit exact confirmation.
[CmdletBinding()]
param(
    [ValidateSet('AuthenticateOnly','Apply')][string]$Mode = 'AuthenticateOnly',
    [string]$InputRoot = 'C:\QaInputs',
    [string]$ConfirmLocalApply = ''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Expected = @{
    'PS5-Windows-Hub-0.1.6.zip' = @{Size=[int64]85097689; Sha='4dfe10e04c87ee96e613df3c691ed57269547e2f6b2f5289a6a56a88474de22c'}
    'manifest.json' = @{Size=[int64]379; Sha='bb820902c17802b5373c2dbd91cb3f4a923330d180de891b1d1fe8cf9caf02d0'}
    'manifest.sig.base64' = @{Size=[int64]96; Sha='0871569c9ac977c55e412d2ba5ac6f8321a5a975b32b858bfd707008d90d3e58'}
}
$Members = @{
    'PS5-Windows-Hub.exe' = @{Size=[int64]162698240; Sha='b15efd0d5b8f0aee5bda2a2be97da01b07f57559d2546fcb218fabfc6a47a0eb'}
    'PS5-Windows-Hub.dll' = @{Size=[int64]252416; Sha='31d5c08ade1fee27937cb73a80e9a3a2bdb0f4c74ecac289aa0a63aab41fced1'}
}
$PublicSpki = 'MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEijzMLeIFygR8rMMlITN1rfCHTncbjih/+N4uWikQG4y2v+XPS8iuh5w+STGLKG0zBw8oiZw2GwH7cyh/sdRajg=='
$PublicSpkiSha = '773d9d46e3f8904cacdf4b4bcf0ac415db529c2dc11d1b827cc3ca1edb2bca6d'
$StableAsset = 'https://updates.mahmoudaljuorany.store/ps5-windows/stable/releases/v0.1.6/PS5-Windows-Hub-0.1.6.zip'
function Fail([string]$Code) { throw [System.InvalidOperationException]::new($Code) }
function Hex([byte[]]$Bytes) { return ([BitConverter]::ToString($Bytes)).Replace('-','').ToLowerInvariant() }
function HashBytes([byte[]]$Bytes) { $h=[Security.Cryptography.SHA256]::Create();try { return (Hex ($h.ComputeHash($Bytes))) } finally { $h.Dispose() } }
function HashStream($Stream) { $h=[Security.Cryptography.SHA256]::Create();try { return (Hex ($h.ComputeHash($Stream))) } finally { $h.Dispose() } }
function HashFile([string]$File) { $f=[IO.File]::Open($File,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read);try { return (HashStream $f) } finally { $f.Dispose() } }
function PlainFile([string]$Path) {
    $i=Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if($i.PSIsContainer -or ($i.Attributes -band [IO.FileAttributes]::ReparsePoint)) { Fail 'NOT_PHYSICAL_REGULAR_FILE' }
    return $i
}
function RequireHostedIsolation {
    if($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_OS -cne 'Windows' -or $env:PS5_QA_RUNNER_ENV -cne 'github-hosted' -or $env:GITHUB_REPOSITORY -cne 'loudply0-eng/PS5-Windows-Hub-Builder' -or $env:GITHUB_REPOSITORY_ID -cne '1469726932' -or $env:GITHUB_REPOSITORY_OWNER_ID -cne '277810005' -or $env:GITHUB_ACTOR -cne 'loudply0-eng' -or $env:GITHUB_ACTOR_ID -cne '277810005' -or $env:GITHUB_TRIGGERING_ACTOR -cne 'loudply0-eng' -or $env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REF_PROTECTED -cne 'true' -or $env:GITHUB_RUN_ATTEMPT -cne '1' -or $env:GITHUB_SHA -cne $env:PS5_QA_EXPECTED_COMMIT -or $env:GITHUB_SHA -cnotmatch '^[0-9a-f]{40}$' -or $env:GITHUB_RUN_ID -cnotmatch '^[0-9]+$') { Fail 'NOT_EXACT_PROTECTED_GITHUB_HOSTED_RUN' }
    if(-not ([IO.Path]::GetFullPath($InputRoot)).Equals('C:\QaInputs',[StringComparison]::OrdinalIgnoreCase)) { Fail 'INPUT_ROOT_NOT_EXACT' }
    if($env:PS5_EXACT017_QA_AES_KEY -or $env:QA_AES_KEY -or $env:QA_GH_TOKEN -or $env:GH_TOKEN -or $env:GITHUB_TOKEN) { Fail 'TRANSPORT_CREDENTIAL_REACHED_APPLICATION_STAGE' }
    $profiles=@(Get-NetFirewallProfile -PolicyStore ActiveStore -ErrorAction Stop)
    if($profiles.Count -ne 3 -or @($profiles | Where-Object {$_.Enabled -ne 'True'}).Count) { Fail 'FIREWALL_NOT_ENABLED_ALL_PROFILES' }
    $paths=@('C:\QaApply\OriginalApp\PS5-Windows-Hub.exe','C:\QaApply\OriginalApp\PS5WindowsHub.Updater.exe',(Join-Path $env:LOCALAPPDATA 'PS5WindowsHub\Updater\PS5WindowsHub.Updater.exe'))
    for($i=0;$i -lt $paths.Count;$i++){
      foreach($direction in @('Inbound','Outbound')){
        $name='PS5Exact017QA-'+$env:GITHUB_RUN_ID+'-'+$i+'-'+$direction
        $r=Get-NetFirewallRule -PolicyStore ActiveStore -Name $name -ErrorAction Stop
        $p=Get-NetFirewallApplicationFilter -AssociatedNetFirewallRule $r -ErrorAction Stop
        if(@($r).Count -ne 1 -or @($p).Count -ne 1 -or $r.Enabled -ne 'True' -or $r.Action -ne 'Block' -or $r.Direction -ne $direction -or $r.Profile -ne 'Any' -or $p.Program -ine $paths[$i]){Fail 'EXACT_BINARY_NETWORK_BLOCK_MISSING'}
      }
    }
}
function Convert-DerSignature([byte[]]$Der) {
    # Strict canonical DER sequence with two positive short-form integers.
    if($Der.Length -lt 8 -or $Der.Length -gt 72 -or $Der[0] -ne 0x30 -or $Der[1] -ne ($Der.Length-2)) { Fail 'BAD_DER_SEQUENCE' }
    $raw=New-Object byte[] 64
    $pos=2
    for($part=0;$part -lt 2;$part++) {
        if(($pos+2) -gt $Der.Length -or $Der[$pos] -ne 0x02) { Fail 'BAD_DER_INTEGER' }
        $n=[int]$Der[$pos+1]; $pos+=2
        if($n -lt 1 -or $n -gt 33 -or ($pos+$n) -gt $Der.Length) { Fail 'BAD_DER_LENGTH' }
        if(($Der[$pos] -band 0x80) -ne 0) { Fail 'NEGATIVE_DER_INTEGER' }
        if($n -gt 1 -and $Der[$pos] -eq 0) {
            if(($Der[$pos+1] -band 0x80) -eq 0) { Fail 'NONCANONICAL_DER_INTEGER' }
            $pos++; $n--
        }
        if($n -gt 32) { Fail 'P256_INTEGER_TOO_LONG' }
        $dest=$part*32+(32-$n)
        [Array]::Copy($Der,$pos,$raw,$dest,$n)
        $pos+=$n
    }
    if($pos -ne $Der.Length) { Fail 'DER_TRAILING_DATA' }
    return ,$raw
}
function Verify-P256([byte[]]$Message,[byte[]]$Signature) {
    # Pinned public SPKI only; CNG ECC public blob + fixed-size P1363 signature for .NET Framework/PS5.1.
    $spki=[Convert]::FromBase64String($PublicSpki)
    if((HashBytes $spki) -cne $PublicSpkiSha -or $spki.Length -ne 91) { Fail 'WRONG_ORIGINAL_PUBLIC_KEY' }
    if((Hex ($spki[0..26])) -cne '3059301306072a8648ce3d020106082a8648ce3d03010703420004') { Fail 'WRONG_P256_SPKI_FORMAT' }
    $blob=New-Object byte[] 72
    [Array]::Copy([BitConverter]::GetBytes([uint32]0x314B4345),0,$blob,0,4)
    [Array]::Copy([BitConverter]::GetBytes([uint32]32),0,$blob,4,4)
    [Array]::Copy($spki,27,$blob,8,64)
    $k=[Security.Cryptography.CngKey]::Import($blob,[Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    $v=New-Object Security.Cryptography.ECDsaCng -ArgumentList $k
    $h=[Security.Cryptography.SHA256]::Create()
    try {
        $raw=Convert-DerSignature $Signature
        if(-not $v.VerifyHash($h.ComputeHash($Message),$raw)) { Fail 'ORIGINAL_SIGNATURE_INVALID' }
    } finally { $h.Dispose(); $v.Dispose(); $k.Dispose() }
}
function Authenticate {
    foreach($name in $Expected.Keys) {
        $p=Join-Path $InputRoot $name
        $f=PlainFile $p; $pin=$Expected[$name]
        if($f.Length -ne $pin.Size -or (HashFile $p) -cne $pin.Sha) { Fail ('ORIGINAL_INPUT_PIN_MISMATCH:'+ $name) }
    }
    $manifestBytes=[IO.File]::ReadAllBytes((Join-Path $InputRoot 'manifest.json'))
    $sigText=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $InputRoot 'manifest.sig.base64'))).Trim()
    Verify-P256 $manifestBytes ([Convert]::FromBase64String($sigText))
    $m=[Text.Encoding]::UTF8.GetString($manifestBytes) | ConvertFrom-Json
    $expectedFields=@('asset_name','asset_url','minimum_supported_version','release_notes','sha256','size_bytes','version')
    $actualFields=@($m.PSObject.Properties.Name | Sort-Object)
    if(($actualFields -join '|') -cne ($expectedFields -join '|')) { Fail 'WRONG_MANIFEST_SCHEMA' }
    if($m.version -cne '0.1.6' -or $m.minimum_supported_version -cne '0.1.5' -or $m.release_notes -cne 'Version metadata only. No feature or engine changes.' -or $m.asset_name -cne 'PS5-Windows-Hub-0.1.6.zip' -or
       $m.asset_url -cne $StableAsset -or [int64]$m.size_bytes -ne $Expected['PS5-Windows-Hub-0.1.6.zip'].Size -or
       $m.sha256.ToLowerInvariant() -cne $Expected['PS5-Windows-Hub-0.1.6.zip'].Sha) { Fail 'ORIGINAL_MANIFEST_CONTRACT_MISMATCH' }
    if($m.minimum_supported_version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or
       ([version]$m.minimum_supported_version) -gt ([version]'0.1.6')) { Fail 'BAD_MINIMUM_VERSION' }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $InputRoot 'PS5-Windows-Hub-0.1.6.zip'))
    try {
        if($zip.Entries.Count -ne 2) { Fail 'WRONG_ZIP_MEMBER_COUNT' }
        $seen=@{}
        foreach($entry in $zip.Entries) {
            $name=$entry.FullName
            if(-not ($Members.Keys -ccontains $name) -or $seen.ContainsKey($name)) { Fail 'UNEXPECTED_OR_DUPLICATE_ZIP_MEMBER' }
            $attributes=[uint32]($entry.ExternalAttributes -band 0xffffffffL)
            $kind=($attributes -shr 16) -band 0xf000
            if(($attributes -band 0x400) -ne 0 -or $kind -notin @(0,0x8000)) { Fail 'UNSAFE_ZIP_MEMBER_TYPE' }
            $pin=$Members[$name]
            if($entry.Length -ne $pin.Size) { Fail ('MEMBER_SIZE_MISMATCH:'+ $name) }
            $stream=$entry.Open()
            try { $sha=HashStream $stream } finally { $stream.Dispose() }
            if($sha -cne $pin.Sha) { Fail ('MEMBER_SHA_MISMATCH:'+ $name) }
            $seen[$name]=[ordered]@{bytes=$entry.Length;sha256=$sha}
        }
        return [ordered]@{authenticated=$true; version='0.1.6'; minimum_supported_version=$m.minimum_supported_version; zip_sha256=$Expected['PS5-Windows-Hub-0.1.6.zip'].Sha; manifest_sha256=$Expected['manifest.json'].Sha; signature_sha256=$Expected['manifest.sig.base64'].Sha; public_spki_sha256=$PublicSpkiSha; members=$seen}
    } finally { $zip.Dispose() }
}

$CandidateZip='PS5-Windows-Hub-0.1.7.zip'
$CandidateSize=[int64]66235040
$CandidateSha='5685426e8f56db80dd4c5a0f3da78db710f9d35774c30fc31ed50f63a7ec9403'
$CandidateMembers=@{
    'PS5-Windows-Hub.exe'=@{Size=[int64]71725414;Sha='df12a241676b0b42193999ddafbce77ecc815799b4cd6c6beef41ac8e53c4371'}
    'PS5-Windows-Hub.dll'=@{Size=[int64]269312;Sha='411ebfaab385837cb798b4985974a1ab4cd7837eb63689ead480ed254a1a6ad8'}
}
$HelperName='PS5WindowsHub.Updater.exe'
$HelperSize=[int64]161735760
$HelperSha='5dfd06b338debfa6e637a5052491c526d30218d000740c73fd6398f930562607'
$ExpectedCandidateUrl='https://updates.mahmoudaljuorany.store/ps5-windows/stable/releases/v0.1.7/PS5-Windows-Hub-0.1.7.zip'
$Utf8=[Text.UTF8Encoding]::new($false,$true)
function AssertPin([string]$Path,[int64]$Size,[string]$Sha) {
    $f=PlainFile $Path
    if($f.Length -ne $Size -or (HashFile $Path) -cne $Sha){Fail 'EXACT_LOCAL_FILE_PIN_MISMATCH'}
}
function CandidateContract([byte[]]$Bytes,[byte[]]$Der) {
    if($Bytes.Length -lt 2 -or $Bytes.Length -gt 8192){Fail 'CANDIDATE_MANIFEST_SIZE_INVALID'}
    Verify-P256 $Bytes $Der
    $m=$Utf8.GetString($Bytes) | ConvertFrom-Json
    $fields=@($m.PSObject.Properties.Name | Sort-Object)
    if(($fields -join '|') -cne 'asset_name|asset_url|minimum_supported_version|release_notes|sha256|size_bytes|version'){Fail 'CANDIDATE_WRONG_MANIFEST_SCHEMA'}
    $notes=$m.release_notes
    if($m.version -cne '0.1.7' -or $m.minimum_supported_version -cne '0.1.5' -or $m.asset_name -cne $CandidateZip -or
       $m.asset_url -cne $ExpectedCandidateUrl -or ($m.size_bytes -isnot [int] -and $m.size_bytes -isnot [long]) -or [int64]$m.size_bytes -ne $CandidateSize -or
       $m.sha256 -cne $CandidateSha -or $notes -isnot [string] -or $notes.Length -gt 2048){Fail 'CANDIDATE_SIGNED_MANIFEST_CONTRACT_MISMATCH'}
    if(([version]$m.version) -le ([version]'0.1.6') -or ([version]$m.minimum_supported_version) -gt ([version]'0.1.6')){Fail 'CANDIDATE_NOT_PERMITTED_FORWARD_UPDATE'}
    return $m
}
function RequireRejected([scriptblock]$Action,[string]$ExpectedCode) {
    $caught=$false
    try { & $Action | Out-Null } catch { if($_.Exception.Message -cne $ExpectedCode){Fail 'NEGATIVE_FIXTURE_WRONG_FAILURE'};$caught=$true }
    if(!$caught){Fail 'NEGATIVE_FIXTURE_WRONGLY_ACCEPTED'}
}
function VerifyMembers([string]$Archive,[hashtable]$Pins) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z=[IO.Compression.ZipFile]::OpenRead($Archive)
    try{
        if($z.Entries.Count -ne 2){Fail 'EXACT_TWO_ROOT_MEMBERS_REQUIRED'}
        $seen=@{}
        foreach($e in $z.Entries){
            if($Pins.Keys -cnotcontains $e.FullName -or $seen.ContainsKey($e.FullName)){Fail 'UNEXPECTED_ZIP_MEMBER'}
            $attributes=[uint32]($e.ExternalAttributes -band 0xffffffffL)
            $kind=($attributes -shr 16) -band 0xf000
            if(($attributes -band 0x400) -ne 0 -or $kind -notin @(0,0x8000)){Fail 'UNSAFE_ZIP_MEMBER_TYPE'}
            $pin=$Pins[$e.FullName]
            if($e.Length -ne $pin.Size){Fail 'ZIP_MEMBER_SIZE_MISMATCH'}
            $st=$e.Open();try{$sha=HashStream $st}finally{$st.Dispose()}
            if($sha -cne $pin.Sha){Fail 'ZIP_MEMBER_SHA_MISMATCH'}
            $seen[$e.FullName]=$true
        }
        if($seen.Count -ne 2){Fail 'WRONG_ZIP_MEMBER_COUNT'}
    }finally{$z.Dispose()}
}
function AuthCandidate {
    $mf=Join-Path $InputRoot 'candidate-manifest.json'
    $sg=Join-Path $InputRoot 'candidate-manifest.sig.base64'
    $mfInfo=PlainFile $mf;$sgInfo=PlainFile $sg
    if($mfInfo.Length -ne 525 -or (HashFile $mf) -cne 'b6b21b241462c7d54ac11897245c1246b0d28830724914f8e3dd88bd1e04a2f7' -or $sgInfo.Length -lt 80 -or $sgInfo.Length -gt 110){Fail 'CANDIDATE_METADATA_BOUND'}
    $b=[IO.File]::ReadAllBytes($mf);$st=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($sg)).Trim()
    if($st -cnotmatch '^[A-Za-z0-9+/]+={0,2}$'){Fail 'CANDIDATE_SIGNATURE_ENCODING'}
    $der=[Convert]::FromBase64String($st)
    if([Convert]::ToBase64String($der) -cne $st){Fail 'CANDIDATE_NONCANONICAL_SIGNATURE_ENCODING'}
    $null=CandidateContract $b $der
    # Authenticated harmless negative fixtures in memory only, before any candidate staging.
    $changed=[byte[]]($b.Clone());$changed[0]=$changed[0] -bxor 1
    RequireRejected {CandidateContract $changed $der} 'ORIGINAL_SIGNATURE_INVALID'
    $changedDER=[byte[]]($der.Clone());$changedDER[$changedDER.Length-1]=$changedDER[$changedDER.Length-1] -bxor 1
    RequireRejected {CandidateContract $b $changedDER} 'ORIGINAL_SIGNATURE_INVALID'
    $oldB=[IO.File]::ReadAllBytes((Join-Path $InputRoot 'manifest.json'))
    $oldSig=[Convert]::FromBase64String([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $InputRoot 'manifest.sig.base64'))).Trim())
    RequireRejected {CandidateContract $oldB $oldSig} 'CANDIDATE_SIGNED_MANIFEST_CONTRACT_MISMATCH'
    $zip=Join-Path $InputRoot $CandidateZip
    AssertPin $zip $CandidateSize $CandidateSha;VerifyMembers $zip $CandidateMembers
    $helper=Join-Path $InputRoot $HelperName;AssertPin $helper $HelperSize $HelperSha
    return [ordered]@{authenticated=$true;version='0.1.7';minimum_supported_version='0.1.5';package_sha256=$CandidateSha;manifest_sha256=(HashFile $mf);signature_sha256=(HashFile $sg);helper_sha256=$HelperSha;tampered_manifest_rejected=$true;tampered_signature_rejected=$true;authenticated_016_rollback_rejected=$true;two_members_exact=$true}
}
function PhysicalDir([string]$Path) {
    $p=[IO.Path]::GetFullPath($Path)
    if($p -ine $Path){Fail 'NONCANONICAL_GUEST_PATH'}
    $d=[IO.DirectoryInfo]::new($p)
    while($null -ne $d){
        if(!$d.Exists -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){Fail 'GUEST_REPARSE_PARENT_REFUSED'}
        $d=$d.Parent
    }
    return $p
}
function NewFreshDir([string]$Path) {
    if(Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue){Fail 'FRESH_GUEST_DIRECTORY_ALREADY_EXISTS'}
    [void](PhysicalDir ([IO.Path]::GetDirectoryName($Path)))
    New-Item -ItemType Directory -Path $Path|Out-Null
    [void](PhysicalDir $Path)
}
function ExtractPinned([string]$Archive,[string]$Dest,[hashtable]$Pins) {
    [void](PhysicalDir $Dest)
    $z=[IO.Compression.ZipFile]::OpenRead($Archive)
    try{
        foreach($name in $Pins.Keys){
            $entry=$z.GetEntry($name)
            if($null -eq $entry -or $entry.Length -ne $Pins[$name].Size){Fail 'EXTRACT_MEMBER_PIN_MISMATCH'}
            $target=Join-Path $Dest $name
            $a=$entry.Open()
            try{$b=[IO.File]::Open($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);try{$a.CopyTo($b)}finally{$b.Dispose()}}finally{$a.Dispose()}
            AssertPin $target $Pins[$name].Size $Pins[$name].Sha
        }
    }finally{$z.Dispose()}
}

# Capture only fresh, synthetic guest-owned application and updater trees.
# No guessing backup paths; a matching hash is only a recovery candidate.
function Get-GuestApplyInventory([hashtable]$Roots,[switch]$After) {
    RequireHostedIsolation
    $expectedApp='C:\QaApply\OriginalApp'
    $expectedData=Join-Path (PhysicalDir $env:LOCALAPPDATA) 'PS5WindowsHub'
    if($Roots.Count -ne 3 -or $Roots.App -ine $expectedApp -or
        $Roots.Updates -ine (Join-Path $expectedData 'Updates') -or
        $Roots.Updater -ine (Join-Path $expectedData 'Updater')){Fail 'INVENTORY_ROOT_MISMATCH'}
    $records=New-Object 'System.Collections.Generic.List[object]'
    [int64]$total=0
    foreach($label in @('App','Updates','Updater')){
        $rootPath=[string]$Roots[$label]
        [void](PhysicalDir ([IO.Path]::GetDirectoryName($rootPath)))
        try{$rootItem=Get-Item -LiteralPath $rootPath -Force -ErrorAction Stop}
        catch [System.Management.Automation.ItemNotFoundException] {
            if(!$After -or $label -eq 'App'){Fail 'REQUIRED_INVENTORY_ROOT_ABSENT'}
            $records.Add([ordered]@{path=$label;kind='absent';size=[int64]0;sha256=''})
            continue
        }
        if(!$rootItem.PSIsContainer -or ($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint)){Fail 'INVENTORY_ROOT_NOT_PHYSICAL'}
        [void](PhysicalDir $rootPath)
        $records.Add([ordered]@{path=$label;kind='dir';size=[int64]0;sha256=''})
        $queue=New-Object 'System.Collections.Generic.Queue[string]'
        $queue.Enqueue($rootPath)
        while($queue.Count -gt 0){
            $dir=$queue.Dequeue()
            [void](PhysicalDir $dir)
            foreach($entry in @(Get-ChildItem -LiteralPath $dir -Force -ErrorAction Stop|Sort-Object Name)){
                if($records.Count -ge 512){Fail 'INVENTORY_COUNT_BOUND'}
                $entryPath=$entry.FullName
                $prefix=$rootPath.TrimEnd('\')+'\'
                if(!$entryPath.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){Fail 'INVENTORY_SCOPE_ESCAPE'}
                if($entry.Attributes -band [IO.FileAttributes]::ReparsePoint){Fail 'INVENTORY_REPARSE_REFUSED'}
                $relative=$label+'/'+$entryPath.Substring($prefix.Length).Replace('\','/')
                if(($relative.Split('/').Length) -gt 16){Fail 'INVENTORY_DEPTH_BOUND'}
                if($entry.PSIsContainer){
                    [void](PhysicalDir $entryPath)
                    $records.Add([ordered]@{path=$relative;kind='dir';size=[int64]0;sha256=''})
                    $queue.Enqueue($entryPath)
                    continue
                }
                $item=PlainFile $entryPath
                [int64]$size=$item.Length
                $stamp=$item.LastWriteTimeUtc.Ticks
                if($size -lt 0 -or $size -gt 200MB -or ($total+$size) -gt 3GB){Fail 'INVENTORY_BYTES_BOUND'}
                $total+=$size
                $sha=HashFile $entryPath
                $end=PlainFile $entryPath
                if($end.Length -ne $size -or $end.LastWriteTimeUtc.Ticks -ne $stamp){Fail 'INVENTORY_FILE_CHANGED_DURING_READ'}
                $records.Add([ordered]@{path=$relative;kind='file';size=$size;sha256=$sha})
            }
        }
    }
    return [ordered]@{entry_count=$records.Count;file_bytes=$total;entries=@($records.ToArray())}
}
function Compare-GuestApplyInventories($Before,$After) {
    $index=@{};foreach($r in $Before.entries){if($index.ContainsKey($r.path)){Fail 'INVENTORY_DUPLICATE_PATH'};$index[$r.path]=$r}
    $seen=@{};$changed=New-Object 'System.Collections.Generic.List[object]'
    $oldMatches=New-Object 'System.Collections.Generic.List[object]'
    foreach($r in $After.entries){
        if($seen.ContainsKey($r.path)){Fail 'INVENTORY_DUPLICATE_PATH'}
        $seen[$r.path]=$true
        $old=$index[$r.path]
        if($null -ne $old -and $old.kind -ceq $r.kind -and $old.size -eq $r.size -and $old.sha256 -ceq $r.sha256){continue}
        $changed.Add($r)
        if($r.kind -cne 'file'){continue}
        foreach($name in $Members.Keys){
            if($r.size -eq $Members[$name].Size -and $r.sha256 -ceq $Members[$name].Sha){
                $oldMatches.Add([ordered]@{path=$r.path;exact_original_member=$name;size=$r.size;sha256=$r.sha256})
            }
        }
    }
    $removed=New-Object 'System.Collections.Generic.List[object]'
    foreach($r in $Before.entries){if(!$seen.ContainsKey($r.path)){$removed.Add($r)}}
    return [ordered]@{schema='guest-apply-observation-v1';before=$Before;after=$After;new_or_changed=@($changed.ToArray());removed=@($removed.ToArray());exact_original_member_candidates=@($oldMatches.ToArray());backup_authority_established=$false;automatic_rollback_proven=$false}
}

function AssertAssembly([string]$Path,[string]$Version) {
    $id=[Reflection.AssemblyName]::GetAssemblyName($Path);$token=$id.GetPublicKeyToken()
    if($id.Name -cne 'PS5-Windows-Hub' -or $id.Version.ToString() -cne $Version -or ($null -ne $token -and $token.Length -ne 0)){Fail 'ASSEMBLY_IDENTITY_MISMATCH'}
}
function ExactProcess([int]$Id,[string]$Path) {
    $p=Get-Process -Id $Id -ErrorAction Stop
    if([IO.Path]::GetFullPath($p.Path) -ine $Path){Fail 'GUEST_CHILD_PATH_MISMATCH'}
    return $p
}
function AwaitWindow([int]$Id,[string]$Path,[string]$Title,[int]$Seconds=45) {
    $until=[DateTime]::UtcNow.AddSeconds($Seconds)
    do{
        $p=ExactProcess $Id $Path
        $p.Refresh()
        if($p.MainWindowHandle -ne 0 -and $p.MainWindowTitle -ceq $Title){return $p}
        Start-Sleep -Milliseconds 250
    }while([DateTime]::UtcNow -lt $until)
    Fail 'EXPECTED_GUEST_ORIGINAL_OR_CANDIDATE_WINDOW_NOT_OBSERVED'
}
function SnapshotPins([string[]]$Paths) {
    $out=@{};foreach($p in $Paths){$i=PlainFile $p;if($i.Length -gt 200MB){Fail 'SYNTHETIC_FILE_BOUND'};$out[$p]=@{Size=$i.Length;Sha=(HashFile $p)}}
    return $out
}
function PreservePins([hashtable]$Pins) {
    foreach($p in $Pins.Keys){AssertPin $p $Pins[$p].Size $Pins[$p].Sha}
}

# Actual candidate UI only, scoped exact PID + native handle. No engine/game activation.
function VerifyCandidateDiagnostic([int]$Id,[string]$Exe) {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class GuestPs5Native {
 delegate bool Callback(IntPtr h,IntPtr l);
 [DllImport("user32.dll")] static extern bool EnumWindows(Callback e,IntPtr l);
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint p);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder t,int n);
 [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
 public static IntPtr Find(int p,string title){IntPtr found=IntPtr.Zero;int n=0;EnumWindows((h,l)=>{uint id;GetWindowThreadProcessId(h,out id);if(id!=(uint)p||!IsWindowVisible(h))return true;var t=new StringBuilder(512);GetWindowText(h,t,t.Capacity);if(t.ToString()==title){found=h;n++;}return true;},IntPtr.Zero);return n==1?found:IntPtr.Zero;}
 public static bool Message(IntPtr h,int p,uint msg){uint id;GetWindowThreadProcessId(h,out id);return id==(uint)p&&PostMessage(h,msg,IntPtr.Zero,IntPtr.Zero);}
}
'@
    function Modal([string]$Title) {
        for($i=0;$i -lt 120;$i++){
            $h=[GuestPs5Native]::Find($Id,$Title)
            if($h -ne [IntPtr]::Zero){
                $e=[System.Windows.Automation.AutomationElement]::FromHandle($h)
                if($e.Current.ProcessId -ne $Id -or [IntPtr]$e.Current.NativeWindowHandle -ne $h){Fail 'GUEST_UI_HANDLE_PID_MISMATCH'}
                return $e
            }
            Start-Sleep -Milliseconds 250
        }
        Fail 'GUEST_EXACT_UI_WINDOW_NOT_FOUND'
    }
    function ByType($Container,$Type) {
        $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,$Type)
        return @($Container.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition))
    }
    function Btn($Container,[string]$Name,[switch]$CanScroll) {
        $h=@(ByType $Container ([System.Windows.Automation.ControlType]::Button)|Where-Object {$_.Current.ProcessId -eq $Id -and $_.Current.Name -ceq $Name -and ($CanScroll -or !$_.Current.IsOffscreen)})
        if($h.Count -ne 1){Fail 'GUEST_EXPECTED_EXACT_BUTTON_MISSING'}
        $b=$h[0]
        if($CanScroll -and $b.Current.IsEnabled){$s=$null;if($b.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern,[ref]$s)){$s.ScrollIntoView()};$b.SetFocus();Start-Sleep -Milliseconds 250}
        if($b.Current.IsOffscreen){Fail 'GUEST_EXPECTED_BUTTON_NOT_VISIBLE'}
        return $b
    }
    function Click($Button) {
        if(!$Button.Current.IsEnabled -or $Button.Current.ProcessId -ne $Id -or $Button.Current.NativeWindowHandle -eq 0){Fail 'GUEST_UNSAFE_BUTTON'}
        $Button.SetFocus()
        if(![GuestPs5Native]::Message([IntPtr]$Button.Current.NativeWindowHandle,$Id,0x00F5)){Fail 'GUEST_EXACT_BUTTON_POST_FAILED'}
    }
    $null=ExactProcess $Id $Exe
    $window=Modal 'PS5 Windows Hub | 0.1.7'
    foreach($name in @('تشغيل الألعاب','مكتبة الألعاب','الرسوم والأداء','التعريب والإضافات','الإعدادات العامة')){[void](Btn $window $name)}
    $elf=@(ByType $window ([System.Windows.Automation.ControlType]::Button)|Where-Object {!$_.Current.IsOffscreen -and $_.Current.Name -in @('AnyPS5 / ELF','أداة ELF التجريبية')})
    if($elf.Count){Fail 'GUEST_EXPERIMENTAL_ELF_NAV_VISIBLE'}
    Click (Btn $window 'الإعدادات العامة');Start-Sleep -Milliseconds 300
    [void](Btn $window 'تحقق من التحديثات')
    Click (Btn $window 'فحص البرنامج وسجل اللعبة / Diagnostics' -CanScroll)
    $dialog=Modal 'تشخيص PS5 Windows Hub | Diagnostics'
    $specs=@(
      [ordered]@{tab='سلامة الملفات / Integrity';buttons=@('١. اختيار مجلد البرنامج','٢. فحص الملفات','٣. نسخ التقرير')},
      [ordered]@{tab='تحليل سجل اللعبة / Logs';buttons=@('١. اختيار السجل','٢. تحليل السبب المحتمل','٣. نسخ التقرير')}
    )
    foreach($spec in $specs){
        $tabs=@(ByType $dialog ([System.Windows.Automation.ControlType]::TabItem)|Where-Object {$_.Current.Name -ceq $spec.tab})
        if($tabs.Count -ne 1){Fail 'GUEST_DIAGNOSTIC_TAB_MISSING'}
        $pat=$null;if(!$tabs[0].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern,[ref]$pat)){Fail 'GUEST_DIAGNOSTIC_SELECTION_UNAVAILABLE'}
        $pat.Select();Start-Sleep -Milliseconds 300
        foreach($name in $spec.buttons){[void](Btn $dialog $name)}
    }
    if(![GuestPs5Native]::Message([IntPtr]$dialog.Current.NativeWindowHandle,$Id,0x0010)){Fail 'GUEST_DIAGNOSTIC_CLOSE_POST_FAILED'}
    Write-Host 'ACTUAL_RESTARTED_017_DIAGNOSTIC_MODAL_BOTH_TABS_COPY_CONTROLS_PASS'
}

RequireHostedIsolation
$oldAuth=Authenticate
$newAuth=AuthCandidate
if($Mode -eq 'AuthenticateOnly'){
    [ordered]@{schema='ps5-original-hosted-apply-v1';mode=$Mode;original=$oldAuth;candidate=$newAuth;helper_executed=$false;production_ready=$false;marker='BOTH_ORIGINAL_SIGNED_PACKAGES_AUTHENTICATED_NEGATIVES_REJECTED_NO_APPLY'}|ConvertTo-Json -Depth 10
    return
}
if($ConfirmLocalApply -cne 'PS5-HOSTED-APPLY-EXACT-0.1.7'){Fail 'EXPLICIT_HOSTED_APPLY_CONFIRMATION_REQUIRED'}
RequireHostedIsolation
$root='C:\QaApply'
$local=PhysicalDir $env:LOCALAPPDATA
$desktop=PhysicalDir ([Environment]::GetFolderPath('DesktopDirectory'))
$data=Join-Path $local 'PS5WindowsHub';$logs=Join-Path $desktop 'PS5 Hub Logs'
foreach($p in @($root,$data,$logs)){if(Get-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue){Fail 'GUEST_NOT_FRESH'}}
$base=$null;$updated=$null;$helper=$null
$startedHelper=$false;$status='NOT_STARTED'
try{
    NewFreshDir $root;NewFreshDir $data;NewFreshDir $logs
    $app=Join-Path $root 'OriginalApp';NewFreshDir $app
    $fixture=Join-Path $root 'SyntheticFixture';NewFreshDir $fixture
    $hubData=Join-Path $app 'HubData';NewFreshDir $hubData
    $appSynthetic=Join-Path $app 'SyntheticOnly';NewFreshDir $appSynthetic
    $dataSynthetic=Join-Path $data 'SyntheticOnly';NewFreshDir $dataSynthetic
    $updates=Join-Path $data 'Updates';NewFreshDir $updates
    $staging=Join-Path $updates 'Staging';NewFreshDir $staging
    $slot=Join-Path $staging ([Guid]::NewGuid().ToString('N'));NewFreshDir $slot
    $payload=Join-Path $slot 'payload';NewFreshDir $payload
    $helperDir=Join-Path $data 'Updater';NewFreshDir $helperDir
    $oldZip=Join-Path $InputRoot 'PS5-Windows-Hub-0.1.6.zip'
    AssertPin $oldZip $Expected['PS5-Windows-Hub-0.1.6.zip'].Size $Expected['PS5-Windows-Hub-0.1.6.zip'].Sha
    ExtractPinned $oldZip $app $Members
    $baseExe=Join-Path $app 'PS5-Windows-Hub.exe';$baseDll=Join-Path $app 'PS5-Windows-Hub.dll'
    AssertAssembly $baseDll '0.1.6.0'
    $helperOriginal=Join-Path $app $HelperName;Copy-Item -LiteralPath (Join-Path $InputRoot $HelperName) -Destination $helperOriginal
    AssertPin $helperOriginal $HelperSize $HelperSha
    $helperCopy=Join-Path $helperDir $HelperName;Copy-Item -LiteralPath $helperOriginal -Destination $helperCopy
    AssertPin $helperCopy $HelperSize $HelperSha
    $reference=Join-Path $fixture 'qa-reference.pkg';$log=Join-Path $fixture 'qa.log'
    [IO.File]::WriteAllText($reference,'inert synthetic reference; not a game',$Utf8)
    [IO.File]::WriteAllText($log,('synthetic startup'+[Environment]::NewLine+'VK_ERROR_DEVICE_LOST'+[Environment]::NewLine+'process exited code 1'),$Utf8)
    $state=Join-Path $data 'hub-state.json';$auto=Join-Path $hubData 'AutomaticUpdates.txt';$appearance=Join-Path $hubData 'Appearance.json'
    $synthetic=[ordered]@{SchemaVersion=1;KytyDirectory='';LastSelectedGame='';EngineMode=0;HubEveryVblank=$false;Fullscreen=$true;ShowFpsOverlay=$false;ShaderCache=$true;IntelCompatibility=$false;RelaxedShaders=$false;GuestLog=$true;VulkanValidation=$false;ShaderValidation=$false;RefreshRate=120;SystemLanguage=21;LibraryGames=@($reference);ScanRoots=@();Profiles=@()}
    [IO.File]::WriteAllText($state,($synthetic|ConvertTo-Json -Depth 5),$Utf8)
    [IO.File]::WriteAllText($auto,'off',$Utf8)
    [IO.File]::WriteAllText($appearance,'{"Background":0,"Accent":-11371538,"Language":0}',$Utf8)
    $canaries=@((Join-Path $dataSynthetic 'QA-CANARY-Preferences.txt'),(Join-Path $dataSynthetic 'QA-CANARY-Library.txt'),(Join-Path $logs 'QA-CANARY-Logs.txt'),(Join-Path $appSynthetic 'QA-CANARY-InstallData.txt'),$reference,$log)
    foreach($p in $canaries){if(!(Test-Path -LiteralPath $p)){[IO.File]::WriteAllText($p,'synthetic marker only',$Utf8)}}
    $immutablePins=SnapshotPins ($canaries+@($auto,$appearance,$helperOriginal))
    # Re-authenticate candidate just before extracting into the actual original helper's guest-only staging shape.
    $null=AuthCandidate
    ExtractPinned (Join-Path $InputRoot $CandidateZip) $payload $CandidateMembers
    AssertAssembly (Join-Path $payload 'PS5-Windows-Hub.dll') '0.1.7.0'
    # Actual source smoke-test variables explicitly disabled; no game or engine files exist.
    Remove-Item Env:PS5HUB_RAYMARCH_TEST -ErrorAction SilentlyContinue
    RequireHostedIsolation
    $base=Start-Process -FilePath $baseExe -WorkingDirectory $app -WindowStyle Normal -PassThru
    $base=AwaitWindow $base.Id $baseExe 'PS5 Windows Hub | 0.1.6'
    AssertPin $baseExe $Members['PS5-Windows-Hub.exe'].Size $Members['PS5-Windows-Hub.exe'].Sha
    PreservePins $immutablePins
    $before=Get-Content -LiteralPath $state -Raw|ConvertFrom-Json
    foreach($key in $synthetic.Keys){
        if($key -in @('LibraryGames','Profiles','ScanRoots','LastSelectedGame')){continue}
        $prop=$before.PSObject.Properties[$key];if($null -eq $prop -or $prop.Value -ne $synthetic[$key]){Fail 'ORIGINAL_SYNTHETIC_PREF_NOT_OBSERVED'}
    }
    if(@($before.LibraryGames).Count -ne 1 -or $before.LibraryGames[0] -ine $reference -or @($before.ScanRoots).Count -or @($before.Profiles).Count){Fail 'ORIGINAL_SYNTHETIC_LIBRARY_NOT_OBSERVED'}
    $statePin=SnapshotPins @($state)
    $status='ORIGINAL_AUTHENTICATED_PARENT_RUNNING'
    Write-Host 'ACTUAL_016_ORIGINAL_SYNTHETIC_PARENT_READY_NO_GAME'
    # Exact recovered public contract: original standalone helper CLI, exact guest paths and real parent.
    RequireHostedIsolation
    $null=ExactProcess $base.Id $baseExe
    AssertPin $helperCopy $HelperSize $HelperSha
    foreach($n in $CandidateMembers.Keys){AssertPin (Join-Path $payload $n) $CandidateMembers[$n].Size $CandidateMembers[$n].Sha}
    $inventoryRoots=@{App=$app;Updates=$updates;Updater=$helperDir}
    $inventoryBefore=Get-GuestApplyInventory $inventoryRoots
    # Match recovered launcher semantics with typed .NET arguments (PowerShell 7).
    $expectedHelperDir=[IO.Path]::GetFullPath((Join-Path $data 'Updater'))
    $expectedHelper=[IO.Path]::GetFullPath((Join-Path $expectedHelperDir $HelperName))
    $stagingPrefix=[IO.Path]::GetFullPath((Join-Path $data 'Updates\Staging')).TrimEnd('\')+'\'
    $fullPayload=[IO.Path]::GetFullPath($payload)
    if([IO.Path]::GetFullPath($helperCopy) -ine $expectedHelper -or
       [IO.Path]::GetFullPath($helperDir) -ine $expectedHelperDir -or
       !$fullPayload.StartsWith($stagingPrefix,[StringComparison]::OrdinalIgnoreCase)){
        Fail 'ORIGINAL_LAUNCH_PATH_CONTRACT_REFUSED'
    }
    $psi=[Diagnostics.ProcessStartInfo]::new()
    $psi.FileName=$expectedHelper
    $psi.WorkingDirectory=$expectedHelperDir
    $psi.UseShellExecute=$false
    $psi.CreateNoWindow=$true
    foreach($arg in @('--install-dir',([IO.Path]::GetFullPath($app).TrimEnd('\')),'--payload-dir',$fullPayload,'--parent-pid',$base.Id.ToString([Globalization.CultureInfo]::InvariantCulture))){
        $psi.ArgumentList.Add([string]$arg)
    }
    $helper=[Diagnostics.Process]::Start($psi)
    if($null -eq $helper){Fail 'ORIGINAL_HELPER_START_FAILED'}
    $startedHelper=$true;$status='GUEST_HELPER_STARTED'
    # Keep actual parent normal exit and fail-closed acceptance, never force restart.
    if(!$base.HasExited -and !$base.CloseMainWindow()){Fail 'ORIGINAL_PARENT_NORMAL_CLOSE_REFUSED'}
    if(!$base.WaitForExit(60000)){Fail 'ORIGINAL_PARENT_NORMAL_CLOSE_TIMEOUT'}
    $wait=[Diagnostics.Stopwatch]::StartNew()
    $helperExited=$false
    for($sample=1;$sample -le 6;$sample++){
        $remaining=[Math]::Max(0,180000-[int]$wait.ElapsedMilliseconds)
        if($helper.WaitForExit([Math]::Min(30000,$remaining))){$helperExited=$true;break}
        try{
            $helper.Refresh()
            if($helper.HasExited){$helperExited=$true;break}
            # No paths, command line, titles, process dumps, or contents in logs.
            $stat=[ordered]@{sample=$sample;elapsed_ms=[int]$wait.ElapsedMilliseconds;cpu_ms=[int64]$helper.TotalProcessorTime.TotalMilliseconds;threads=$helper.Threads.Count;working_set_bytes=$helper.WorkingSet64;parent_exited=$base.HasExited}
            Write-Host ('GUEST_HELPER_WAIT_METADATA '+($stat|ConvertTo-Json -Compress))
        }catch{
            Write-Host ('GUEST_HELPER_WAIT_METADATA_UNAVAILABLE sample='+$sample)
        }
        if($wait.ElapsedMilliseconds -ge 180000){break}
    }
    if(!$helperExited -and !$helper.WaitForExit(0)){Fail 'GUEST_HELPER_EXIT_TIMEOUT_DISCARD_GUEST'}
    if($helper.ExitCode -ne 0){
        Write-Host ('GUEST_HELPER_EXIT_CODE='+$helper.ExitCode)
        Fail 'GUEST_HELPER_NONZERO_EXIT'
    }
    $status='GUEST_HELPER_EXIT0'
    $inventoryAfter=Get-GuestApplyInventory $inventoryRoots -After
    $inventoryEvidence=Compare-GuestApplyInventories $inventoryBefore $inventoryAfter
    Write-Host ('GUEST_HELPER_INVENTORY_OBSERVED_ORIGINAL_MEMBER_CANDIDATES='+$inventoryEvidence.exact_original_member_candidates.Count)
    foreach($n in $CandidateMembers.Keys){AssertPin (Join-Path $app $n) $CandidateMembers[$n].Size $CandidateMembers[$n].Sha}
    AssertAssembly $baseDll '0.1.7.0';PreservePins $immutablePins
    PreservePins $statePin
    # Require actual helper restart rather than manually substitute a successful launch.
    $deadline=[DateTime]::UtcNow.AddSeconds(60)
    do{
        $matches=@(Get-Process -Name 'PS5-Windows-Hub' -ErrorAction SilentlyContinue|Where-Object {$_.Id -ne $base.Id -and $_.Path -ieq $baseExe})
        if($matches.Count -eq 1){$updated=$matches[0];break}
        if($matches.Count -gt 1){Fail 'MULTIPLE_RESTARTED_GUEST_CANDIDATES'}
        Start-Sleep -Milliseconds 250
    }while([DateTime]::UtcNow -lt $deadline)
    if($null -eq $updated){Fail 'ACTUAL_UPDATER_RESTART_NOT_OBSERVED'}
    $updated=AwaitWindow $updated.Id $baseExe 'PS5 Windows Hub | 0.1.7'
    VerifyCandidateDiagnostic $updated.Id $baseExe
    PreservePins $immutablePins;PreservePins $statePin
    RequireHostedIsolation
    $status='GUEST_LOCAL_APPLY_SUCCESS'
    [ordered]@{schema='ps5-original-hosted-apply-v1';mode=$Mode;original=$oldAuth;candidate=$newAuth;helper_executed=$startedHelper;helper_exit0=$true;actual_restart_observed=$true;candidate_017_members_exact=$true;synthetic_state_byte_exact=$true;synthetic_preferences_byte_exact=$true;synthetic_canaries_6_exact=$true;original_helper_preserved=$true;actual_diagnostic_modal_both_tabs_controls=$true;per_binary_inbound_outbound_firewall_verified=$true;actual_feed_discovery_tested=$false;game_executed=$false;production_ready=$false;recovery_observation=$inventoryEvidence;marker='ORIGINAL_HELPER_HOSTED_APPLY_PASS_NO_PUBLICATION_NO_GAME'}|ConvertTo-Json -Depth 10
    Write-Host 'Actual restarted candidate observed in disposable hosted QA. Runner cleanup follows.'
}catch{
    Write-Host ('FAILED_GUEST_APPLY_STAGE='+$status)
    Write-Host 'DISPOSABLE_HOSTED_RUNNER_ONLY. DO NOT RETRY OR SUBSTITUTE MANUAL RESTART.'
    if($null -ne $updated){try{$null=(ExactProcess $updated.Id $baseExe).CloseMainWindow()}catch{}}
    if(!$startedHelper -and $null -ne $base){try{$null=(ExactProcess $base.Id $baseExe).CloseMainWindow()}catch{}}
    throw
}
