# Shared cleanup guard. Only exact, fresh, explicitly created hosted-runner targets are eligible.
Set-StrictMode -Version Latest
function Assert-PhysicalDirectory([string]$Path) {
    if(![IO.Path]::IsPathFullyQualified($Path)){throw 'CLEANUP_DIRECTORY_NOT_ABSOLUTE'}
    $full=[IO.Path]::GetFullPath($Path)
    if($full.TrimEnd('\') -ine $Path.TrimEnd('\')){throw 'CLEANUP_DIRECTORY_NOT_CANONICAL'}
    $d=[IO.DirectoryInfo]::new($full)
    while($null -ne $d){
        if(!$d.Exists -or ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'CLEANUP_REPARSE_ANCESTOR_REJECTED'}
        $d=$d.Parent
    }
    return $full
}
function Remove-ExactlyOwnedTree([string]$Target,[string]$Parent,[string]$Leaf) {
    $physicalParent=Assert-PhysicalDirectory $Parent
    if([IO.Path]::GetFileName($Leaf) -cne $Leaf -or $Leaf -in @('.','..') -or ![IO.Path]::IsPathFullyQualified($Target)){throw 'CLEANUP_LEAF_REJECTED'}
    $expected=Join-Path $physicalParent $Leaf
    if([IO.Path]::GetFullPath($Target) -ine $expected -or $Target -ine $expected){throw 'CLEANUP_TARGET_MISMATCH'}
    # Get-Item with -Force detects links rather than following an arbitrary tree.
    $item=Get-Item -LiteralPath $Target -Force -ErrorAction SilentlyContinue
    if($null -eq $item){return}
    if(!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'CLEANUP_ROOT_REPARSE'}
    [void](Assert-PhysicalDirectory $Target)
    $stack=[Collections.Generic.Stack[string]]::new()
    $stack.Push($Target)
    while($stack.Count -gt 0){
        $dir=$stack.Pop()
        foreach($child in Get-ChildItem -LiteralPath $dir -Force -ErrorAction Stop){
            if($child.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'CLEANUP_CHILD_REPARSE_REJECTED'}
            if($child.PSIsContainer){$stack.Push($child.FullName)}
        }
    }
    Remove-Item -LiteralPath $Target -Recurse -Force -ErrorAction Stop
    if(Get-Item -LiteralPath $Target -Force -ErrorAction SilentlyContinue){throw 'CLEANUP_TARGET_REMAINS'}
}
function Remove-RunOwnedWork {
    if($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_REPOSITORY -cne 'loudply0-eng/PS5-Windows-Hub-Builder' -or $env:GITHUB_REF -cne 'refs/heads/main'){throw 'CLEANUP_RUNNER_SCOPE_REJECTED'}
    $parent=Assert-PhysicalDirectory $env:RUNNER_TEMP
    $leaf='ps5-original-source-oneoff-20261226'
    $work=Join-Path $parent $leaf
    $item=Get-Item -LiteralPath $work -Force -ErrorAction SilentlyContinue
    if($null -eq $item){Write-Host 'NO_RUN_WORK_ROOT_PRESENT';return}
    [void](Assert-PhysicalDirectory $work)
    $marker=Join-Path $work 'qa-owned-marker.json'
    $m=Get-Item -LiteralPath $marker -Force -ErrorAction Stop
    if($m.PSIsContainer -or ($m.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $m.Length -gt 1024){throw 'CLEANUP_MARKER_REJECTED'}
    $r=Get-Content -LiteralPath $marker -Raw|ConvertFrom-Json
    if($r.run_id -cne $env:GITHUB_RUN_ID -or $r.run_attempt -cne $env:GITHUB_RUN_ATTEMPT){throw 'CLEANUP_MARKER_MISMATCH'}
    Remove-ExactlyOwnedTree $work $parent $leaf
    Write-Host 'RUN_OWNED_SOURCE_AND_COMPILED_FILES_REMOVED_NO_ARTIFACT'
}
