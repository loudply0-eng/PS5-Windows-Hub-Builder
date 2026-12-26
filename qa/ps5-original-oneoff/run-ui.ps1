# Hosted runner only: no user device, original installation, game, helper or production network.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_REPOSITORY -cne 'loudply0-eng/PS5-Windows-Hub-Builder' -or $env:GITHUB_REF -cne 'refs/heads/main'){throw 'RUNNER_SCOPE_REFUSED'}
foreach($s in 'A','B','C','D'){if([Environment]::GetEnvironmentVariable('PS5_QA_20261226_016_SRC_'+$s)){throw 'SOURCE_SECRET_REACHED_UI_STEP'}}
. "$PSScriptRoot\safe-cleanup.ps1"
$runnerTemp=Assert-PhysicalDirectory $env:RUNNER_TEMP
$work=Join-Path $runnerTemp 'ps5-original-source-oneoff-20261226'
[void](Assert-PhysicalDirectory $work)
$harness=Join-Path $work 'harness\OriginalPortUiQa.dll'
$dotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
if(!(Test-Path -LiteralPath $harness -PathType Leaf) -or !(Test-Path -LiteralPath $dotnet -PathType Leaf) -or (Test-Path -LiteralPath (Join-Path $work 'source'))){throw 'COMPILED_ONLY_SCOPE_REQUIRED'}
$localParent=Assert-PhysicalDirectory $env:LOCALAPPDATA
$desktopParent=Assert-PhysicalDirectory ([Environment]::GetFolderPath('DesktopDirectory'))
$harnessParent=Assert-PhysicalDirectory (Join-Path $work 'harness')
$data=Join-Path $localParent 'PS5WindowsHub'
$logs=Join-Path $desktopParent 'PS5 Hub Logs'
$hubdata=Join-Path $harnessParent 'HubData'
foreach($p in @($data,$logs,$hubdata)){if(Get-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue){throw 'RUNNER_NOT_FRESH'}}
$createdData=$false;$createdLogs=$false
Add-Type -TypeDefinition @'
using System;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;
public static class Ps5RunnerIsolation {
  [StructLayout(LayoutKind.Sequential)] struct BasicLimit {
    public long PerProcessUserTimeLimit,PerJobUserTimeLimit;
    public uint LimitFlags;
    public UIntPtr MinimumWorkingSetSize,MaximumWorkingSetSize;
    public uint ActiveProcessLimit;
    public UIntPtr Affinity;
    public uint PriorityClass,SchedulingClass;
  }
  [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount; }
  [StructLayout(LayoutKind.Sequential)] struct ExtendedLimit {
    public BasicLimit BasicLimitInformation; public IoCounters IoInfo;
    public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed;
  }
  [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Startup {
    public uint cb;public string lpReserved,lpDesktop,lpTitle;public uint dwX,dwY,dwXSize,dwYSize,dwXCountChars,dwYCountChars,dwFillAttribute,dwFlags;
    public ushort wShowWindow,cbReserved2;public IntPtr lpReserved2,hStdInput,hStdOutput,hStdError;
  }
  [StructLayout(LayoutKind.Sequential)] struct ProcessInfo {public IntPtr hProcess,hThread;public uint dwProcessId,dwThreadId;}
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attrs,string name);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int kind,IntPtr data,uint len);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool IsProcessInJob(IntPtr process,IntPtr job,out bool result);
  [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool CreateProcess(string app,StringBuilder cmd,IntPtr pAttrs,IntPtr tAttrs,bool inherit,uint flags,IntPtr env,string cwd,ref Startup si,out ProcessInfo pi);
  [DllImport("kernel32.dll",SetLastError=true)] static extern uint ResumeThread(IntPtr thread);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool TerminateProcess(IntPtr process,uint code);
  [DllImport("kernel32.dll",SetLastError=true)] public static extern bool CloseHandle(IntPtr handle);
  [DllImport("kernel32.dll",SetLastError=true)] static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
  [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process,out uint exitCode);
  public sealed class Child {
    public int Pid; public IntPtr Job; public IntPtr ProcessHandle;
  }
  public static uint WaitForExitCode(Child child,uint milliseconds) {
    if(child==null||child.ProcessHandle==IntPtr.Zero)throw new InvalidOperationException("No retained QA process handle");
    uint result=WaitForSingleObject(child.ProcessHandle,milliseconds);
    if(result==258)throw new TimeoutException("QA process timeout");
    if(result!=0)throw new Win32Exception();
    if(!GetExitCodeProcess(child.ProcessHandle,out uint exitCode))throw new Win32Exception();
    if(exitCode==259)throw new InvalidOperationException("Signaled process reported STILL_ACTIVE");
    return exitCode;
  }
  public static void CloseChild(Child child) {
    if(child==null)return;
    // Closing this single-process kill-on-close Job terminates only the isolated QA child if needed.
    if(child.Job!=IntPtr.Zero){CloseHandle(child.Job);child.Job=IntPtr.Zero;}
    if(child.ProcessHandle!=IntPtr.Zero){CloseHandle(child.ProcessHandle);child.ProcessHandle=IntPtr.Zero;}
  }
  public static Child StartSingleProcess(string app,string cwd,string harness,string mode) {
    IntPtr job=CreateJobObject(IntPtr.Zero,null);
    if(job==IntPtr.Zero) throw new Win32Exception();
    IntPtr data=IntPtr.Zero; IntPtr environment=IntPtr.Zero;
    ProcessInfo pi=default;
    bool started=false;
    try {
      var limits=new ExtendedLimit();limits.BasicLimitInformation.LimitFlags=0x2008;limits.BasicLimitInformation.ActiveProcessLimit=1;
      int size=Marshal.SizeOf<ExtendedLimit>();data=Marshal.AllocHGlobal(size);Marshal.StructureToPtr(limits,data,false);
      if(!SetInformationJobObject(job,9,data,(uint)size)) throw new Win32Exception();
      var si=new Startup();si.cb=(uint)Marshal.SizeOf<Startup>();
      var names=new[]{"APPDATA","COMPUTERNAME","ComSpec","HOMEDRIVE","HOMEPATH","LOCALAPPDATA","NUMBER_OF_PROCESSORS","OS","Path","PROCESSOR_ARCHITECTURE","PROCESSOR_IDENTIFIER","ProgramData","ProgramFiles","ProgramFiles(x86)","PUBLIC","SystemDrive","SystemRoot","TEMP","TMP","USERDOMAIN","USERNAME","USERPROFILE","windir"};
      Array.Sort(names,StringComparer.OrdinalIgnoreCase);
      var envText=new StringBuilder();
      foreach(var name in names) {
        string value;
        if(name=="Path"){string sys=Environment.GetEnvironmentVariable("SystemRoot");value=sys+"\\System32;"+sys;}
        else value=Environment.GetEnvironmentVariable(name);
        if(!String.IsNullOrEmpty(value))envText.Append(name).Append('=').Append(value).Append('\0');
      }
      envText.Append('\0');
      environment=Marshal.StringToHGlobalUni(envText.ToString());
      if(mode!="baseline"&&mode!="candidate")throw new InvalidOperationException("Bad QA mode");
    if(!CreateProcess(app,new StringBuilder("\""+app+"\" \""+harness+"\" "+mode),IntPtr.Zero,IntPtr.Zero,false,0x404,environment,cwd,ref si,out pi)) throw new Win32Exception();
      if(!AssignProcessToJobObject(job,pi.hProcess)) throw new Win32Exception();
      if(!IsProcessInJob(pi.hProcess,job,out bool inJob)||!inJob) throw new InvalidOperationException("Process not isolated in single-process job");
      if(ResumeThread(pi.hThread)==uint.MaxValue) throw new Win32Exception();
      started=true;
      return new Child{Pid=(int)pi.dwProcessId,Job=job,ProcessHandle=pi.hProcess};
    } finally {
      if(!started){if(pi.hProcess!=IntPtr.Zero)TerminateProcess(pi.hProcess,1);CloseHandle(job);}
      if(pi.hThread!=IntPtr.Zero)CloseHandle(pi.hThread);
      if(!started&&pi.hProcess!=IntPtr.Zero)CloseHandle(pi.hProcess);
      if(data!=IntPtr.Zero)Marshal.FreeHGlobal(data);
      if(environment!=IntPtr.Zero)Marshal.FreeHGlobal(environment);
    }
  }
}
'@
$profiles=@(Get-NetConnectionProfile -ErrorAction Stop)
if($profiles.Count -eq 0){throw 'ACTIVE_FIREWALL_PROFILE_UNKNOWN'}
$activeNames=@($profiles|ForEach-Object { if($_.NetworkCategory -eq 'DomainAuthenticated'){'Domain'}else{$_.NetworkCategory.ToString()} }|Sort-Object -Unique)
foreach($name in $activeNames){
  $fp=Get-NetFirewallProfile -PolicyStore ActiveStore -Name $name -ErrorAction Stop
  if($fp.Enabled.ToString() -cne 'True'){throw 'FIREWALL_ACTIVE_PROFILE_DISABLED'}
}
$bypass=@(Get-NetFirewallRule -PolicyStore ActiveStore -Enabled True -Action Allow -ErrorAction Stop | Get-NetFirewallSecurityFilter -ErrorAction Stop | Where-Object {$_.OverrideBlockRules -eq $true})
if($bypass.Count -gt 0){throw 'AUTHENTICATED_FIREWALL_BYPASS_RULE_PRESENT'}
$rules=@();$child=$null
function HashFile([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
try{
  foreach($direction in 'Outbound','Inbound'){
    $name='PS5-ORIGINAL-ONEOFF-'+$direction+'-'+[guid]::NewGuid().ToString('N')
    New-NetFirewallRule -Name $name -DisplayName $name -Direction $direction -Program $dotnet -Action Block -Profile Any -Enabled True -ErrorAction Stop|Out-Null
    $rules+= $name
    $rule=Get-NetFirewallRule -PolicyStore ActiveStore -Name $name -ErrorAction Stop
    $filter=$rule|Get-NetFirewallApplicationFilter -ErrorAction Stop
    if($rule.Enabled.ToString() -cne 'True' -or $rule.Action.ToString() -cne 'Block' -or $rule.Direction.ToString() -cne $direction -or $rule.Profile.ToString() -cne 'Any' -or $filter.Program -ine $dotnet){throw 'EXACT_ACTIVE_BLOCK_RULE_NOT_VERIFIED'}
  }
  Write-Host 'EXACT_DOTNET_FIREWALL_BLOCKS_ACTIVE'
  # Create exact synthetic roots only after prevalidation; track ownership before cleanup.
  New-Item -ItemType Directory -Path $data -ErrorAction Stop|Out-Null;$createdData=$true
  New-Item -ItemType Directory -Path $logs -ErrorAction Stop|Out-Null;$createdLogs=$true
  New-Item -ItemType Directory -Path $hubdata -ErrorAction Stop|Out-Null
  $canaries=@((Join-Path $data 'SyntheticOnly\QA-CANARY-Preferences.txt'),(Join-Path $data 'SyntheticOnly\QA-CANARY-Library.txt'),(Join-Path $logs 'QA-CANARY-Logs.txt'),(Join-Path $hubdata 'QA-CANARY-InstallData.txt'))
  $pins=@{}
  foreach($p in $canaries){[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))|Out-Null;[IO.File]::WriteAllText($p,'synthetic marker only',[Text.UTF8Encoding]::new($false));$pins[$p]=HashFile $p}
  $basePin=HashFile (Join-Path $work 'baseline\PS5-Windows-Hub.dll')
  $candidatePin=HashFile (Join-Path $work 'candidate\PS5-Windows-Hub.dll')
  $state=Join-Path $data 'hub-state.json'
  $statePin=''
  foreach($mode in 'baseline','candidate'){
    $child=[Ps5RunnerIsolation]::StartSingleProcess($dotnet,(Join-Path $work $mode),$harness,$mode)
    $exitCode=[Ps5RunnerIsolation]::WaitForExitCode($child,60000)
    Write-Host ("UI_NATIVE_EXIT_CODE="+$mode+":"+[string]$exitCode)
    $path=Join-Path $work ($mode+'-ui.json')
    if(!(Test-Path -LiteralPath $path -PathType Leaf)){throw 'UI_RECEIPT_MISSING'}
    $report=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
    $failure=$report.PSObject.Properties['failure']
    if($exitCode -ne 0){
      # Only harness-generated fixed failure identifier is accepted, not arbitrary source details.
      if($null -ne $failure -and $failure.Value -is [string] -and $failure.Value -cmatch '^[A-Za-z0-9_]{1,100}
    if($mode -ceq 'baseline'){
      if($report.diagnostic_button -or $report.diagnostic_dialog_fixture_tests -or !(Test-Path -LiteralPath $state -PathType Leaf)){throw 'BASELINE_UI_STATE_REQUIRED'}
      $statePin=HashFile $state
      Write-Host 'BASELINE_ACTUAL_GENERAL_SETTINGS_ORIGINAL_CONTROLS_AND_STATE_PASS'
    }else{
      if(!$report.diagnostic_button -or !$report.diagnostic_dialog_fixture_tests -or (HashFile $state) -cne $statePin){throw 'CANDIDATE_UI_OR_STATE_PRESERVATION_FAILED'}
      if($report.clipboard_tested -and $report.clipboard_reason -ceq 'TWO_SYNTHETIC_REPORTS_EXACT'){Write-Host 'ACTUAL_COPY_BUTTONS_TWO_SYNTHETIC_REPORTS_EXACT'}
      elseif(!$report.clipboard_tested -and $report.clipboard_reason -cin @('HOSTED_CLIPBOARD_UNAVAILABLE','HOSTED_CLIPBOARD_NOT_EMPTY')){Write-Host ('COPY_BUTTONS_UNVERIFIED='+$report.clipboard_reason)}
      else{throw 'CLIPBOARD_RECEIPT_INVALID'}
      Write-Host 'CANDIDATE_ACTUAL_SETTINGS_DIAGNOSTICS_BUTTON_AND_TWO_FIXTURE_TABS_PASS'
    }
    foreach($p in $canaries){if((HashFile $p) -cne $pins[$p]){throw 'SYNTHETIC_CANARY_CHANGED'}}
    if((HashFile (Join-Path $work 'baseline\PS5-Windows-Hub.dll')) -cne $basePin -or (HashFile (Join-Path $work 'candidate\PS5-Windows-Hub.dll')) -cne $candidatePin){throw 'COMPILED_DLL_CHANGED'}
    [Ps5RunnerIsolation]::CloseChild($child);$child=$null
  }
  Write-Host 'ORIGINAL_SOURCE_PORT_BASELINE_AND_CANDIDATE_UI_PASS_4_CANARIES_STATE_EXACT_NO_ENGINE_NO_UPDATER_NO_RELEASE'
}
finally{
  if($null -ne $child){[Ps5RunnerIsolation]::CloseChild($child)}
  foreach($ruleName in $rules){Remove-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue}
  # Remove only roots successfully created by this invocation, after exact physical-tree checks.
  if($createdData){Remove-ExactlyOwnedTree $data $localParent 'PS5WindowsHub'}
  if($createdLogs){Remove-ExactlyOwnedTree $logs $desktopParent 'PS5 Hub Logs'}
}
){Write-Host ('UI_GATE_FAILED='+$failure.Value)}
      else{Write-Host 'UI_NONZERO_EXIT_WITHOUT_FIXED_FAILURE_RECEIPT'}
      throw 'ACTUAL_ORIGINAL_UI_TEST_FAILED'
    }
    if($null -ne $failure -or $report.PSObject.Properties['mode'].Value -cne $mode){throw 'UI_RECEIPT_MODE_OR_FAILURE_INVALID'}
    foreach($key in @('actual_mainform','actual_general_settings_button','existing_library_graphics_addons_navigation','existing_language_and_update_controls','normal_close','game_launch','updater_launch','source_or_values_emitted','diagnostic_button','diagnostic_dialog_fixture_tests','clipboard_tested')){
      $prop=$report.PSObject.Properties[$key]
      if($null -eq $prop -or $prop.Value -isnot [bool]){throw 'UI_RECEIPT_BOOLEAN_REQUIRED'}
    }
    if(!$report.actual_mainform -or !$report.actual_general_settings_button -or !$report.existing_library_graphics_addons_navigation -or !$report.existing_language_and_update_controls -or !$report.normal_close -or $report.game_launch -or $report.updater_launch -or $report.source_or_values_emitted){throw 'UI_RECEIPT_INVALID'}
    if($mode -ceq 'baseline'){
      if($report.diagnostic_button -or $report.diagnostic_dialog_fixture_tests -or !(Test-Path -LiteralPath $state -PathType Leaf)){throw 'BASELINE_UI_STATE_REQUIRED'}
      $statePin=HashFile $state
      Write-Host 'BASELINE_ACTUAL_GENERAL_SETTINGS_ORIGINAL_CONTROLS_AND_STATE_PASS'
    }else{
      if(!$report.diagnostic_button -or !$report.diagnostic_dialog_fixture_tests -or (HashFile $state) -cne $statePin){throw 'CANDIDATE_UI_OR_STATE_PRESERVATION_FAILED'}
      if($report.clipboard_tested -and $report.clipboard_reason -ceq 'TWO_SYNTHETIC_REPORTS_EXACT'){Write-Host 'ACTUAL_COPY_BUTTONS_TWO_SYNTHETIC_REPORTS_EXACT'}
      elseif(!$report.clipboard_tested -and $report.clipboard_reason -cin @('HOSTED_CLIPBOARD_UNAVAILABLE','HOSTED_CLIPBOARD_NOT_EMPTY')){Write-Host ('COPY_BUTTONS_UNVERIFIED='+$report.clipboard_reason)}
      else{throw 'CLIPBOARD_RECEIPT_INVALID'}
      Write-Host 'CANDIDATE_ACTUAL_SETTINGS_DIAGNOSTICS_BUTTON_AND_TWO_FIXTURE_TABS_PASS'
    }
    foreach($p in $canaries){if((HashFile $p) -cne $pins[$p]){throw 'SYNTHETIC_CANARY_CHANGED'}}
    if((HashFile (Join-Path $work 'baseline\PS5-Windows-Hub.dll')) -cne $basePin -or (HashFile (Join-Path $work 'candidate\PS5-Windows-Hub.dll')) -cne $candidatePin){throw 'COMPILED_DLL_CHANGED'}
    [void][Ps5RunnerIsolation]::CloseHandle($child.Job);$child=$null;$process.Dispose();$process=$null
  }
  Write-Host 'ORIGINAL_SOURCE_PORT_BASELINE_AND_CANDIDATE_UI_PASS_4_CANARIES_STATE_EXACT_NO_ENGINE_NO_UPDATER_NO_RELEASE'
}
finally{
  if($null -ne $child){[void][Ps5RunnerIsolation]::CloseHandle($child.Job)}
  if($null -ne $process){$process.Dispose()}
  foreach($ruleName in $rules){Remove-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue}
  # Remove only roots successfully created by this invocation, after exact physical-tree checks.
  if($createdData){Remove-ExactlyOwnedTree $data $localParent 'PS5WindowsHub'}
  if($createdLogs){Remove-ExactlyOwnedTree $logs $desktopParent 'PS5 Hub Logs'}
}
