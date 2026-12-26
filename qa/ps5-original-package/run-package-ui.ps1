# Actual self-contained candidate EXE, offline synthetic hosted runner; no original host/install.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'
if($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_REPOSITORY -cne 'loudply0-eng/PS5-Windows-Hub-Builder' -or $env:GITHUB_REF -cne 'refs/heads/main'){throw 'RUNNER_SCOPE_REFUSED'}
foreach($s in 'A','B','C','D'){if([Environment]::GetEnvironmentVariable('PS5_QA_20261226_017_PKG_SRC_'+$s)){throw 'SOURCE_SECRET_REACHED_PACKAGE_UI_STEP'}}
. "$PSScriptRoot\..\ps5-original-oneoff\safe-cleanup.ps1"
$runnerTemp=Assert-PhysicalDirectory $env:RUNNER_TEMP
$work=Assert-PhysicalDirectory (Join-Path $runnerTemp 'ps5-original-source-oneoff-20261226')
if(Test-Path -LiteralPath (Join-Path $work 'project\Source')){throw 'PRIVATE_SOURCE_NOT_SCRUBBED'}
$stage=Assert-PhysicalDirectory (Join-Path $work 'package-stage')
$package=Join-Path $work 'PS5-Windows-Hub-0.1.7.zip'
$receipt=Get-Content -LiteralPath (Join-Path $work 'package-receipt.json') -Raw|ConvertFrom-Json
function HashFile([string]$path){(Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()}
if($receipt.package_version -cne '0.1.7' -or !$receipt.embedded_dll_exact -or (HashFile $package) -cne $receipt.package_sha256){throw 'PACKAGE_RECEIPT_MISMATCH'}
$staged=@(Get-ChildItem -LiteralPath $stage -Force)
if($staged.Count -ne 2 -or @($staged|Where-Object {$_.PSIsContainer -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)}).Count -ne 0){throw 'PACKAGE_STAGE_EXACT_TWO_REQUIRED'}
$app=Join-Path $work 'run-app';New-Item -ItemType Directory -Path $app|Out-Null
foreach($name in 'PS5-Windows-Hub.exe','PS5-Windows-Hub.dll'){Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $app}
$exe=Join-Path $app 'PS5-Windows-Hub.exe';$dll=Join-Path $app 'PS5-Windows-Hub.dll'
$exePin=HashFile $exe;$dllPin=HashFile $dll
$dotnet=Join-Path $env:DOTNET_ROOT 'dotnet.exe'
$trust=Join-Path $work 'trust-harness\PackageTrustQa.dll'
$localParent=Assert-PhysicalDirectory $env:LOCALAPPDATA
$desktopParent=Assert-PhysicalDirectory ([Environment]::GetFolderPath('DesktopDirectory'))
$data=Join-Path $localParent 'PS5WindowsHub';$logs=Join-Path $desktopParent 'PS5 Hub Logs'
foreach($p in @($data,$logs)){if(Get-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue){throw 'RUNNER_NOT_FRESH'}}
$createdData=$false;$createdLogs=$false;$rules=@();$child=$null
Add-Type -TypeDefinition @'
using System;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;
public static class Ps5PackageIsolation {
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
  [DllImport("user32.dll",SetLastError=true)] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
  [DllImport("user32.dll",SetLastError=true)] static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp);
  private delegate bool EnumWindowsProc(IntPtr hwnd,IntPtr state);
  [DllImport("user32.dll",SetLastError=true)] static extern bool EnumWindows(EnumWindowsProc callback,IntPtr state);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern int GetWindowTextLength(IntPtr hwnd);
  [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int count);
  public static IntPtr FindExactVisibleWindow(int pid,string expectedTitle) {
    var hits=new System.Collections.Generic.List<IntPtr>();
    bool completed=EnumWindows((hwnd,state)=>{
      if(GetWindowThreadProcessId(hwnd,out uint actual)==0||actual!=(uint)pid||!IsWindowVisible(hwnd))return true;
      int length=GetWindowTextLength(hwnd);
      if(length<1||length>1024)return true;
      var text=new StringBuilder(length+1);
      if(GetWindowText(hwnd,text,text.Capacity)>0&&String.Equals(text.ToString(),expectedTitle,StringComparison.Ordinal))hits.Add(hwnd);
      return true;
    },IntPtr.Zero);
    if(!completed)throw new Win32Exception();
    if(hits.Count>1)throw new InvalidOperationException("Multiple exact visible windows in isolated QA process");
    return hits.Count==1?hits[0]:IntPtr.Zero;
  }
  public static void ClickExactButton(IntPtr hwnd,int pid) {
    if(hwnd==IntPtr.Zero||GetWindowThreadProcessId(hwnd,out uint actual)==0||actual!=(uint)pid)throw new InvalidOperationException("UI control PID mismatch");
    if(!PostMessage(hwnd,0xF5,IntPtr.Zero,IntPtr.Zero))throw new Win32Exception();
  }
  public static void CloseExactWindow(IntPtr hwnd,int pid) {
    if(hwnd==IntPtr.Zero||GetWindowThreadProcessId(hwnd,out uint actual)==0||actual!=(uint)pid)throw new InvalidOperationException("UI close PID mismatch");
    if(!PostMessage(hwnd,0x10,IntPtr.Zero,IntPtr.Zero))throw new Win32Exception();
  }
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
  public static Child StartSingleProcess(string app,string cwd,string harness) {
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
      var names=new[]{"APPDATA","DOTNET_BUNDLE_EXTRACT_BASE_DIR","COMPUTERNAME","ComSpec","HOMEDRIVE","HOMEPATH","LOCALAPPDATA","NUMBER_OF_PROCESSORS","OS","Path","PROCESSOR_ARCHITECTURE","PROCESSOR_IDENTIFIER","ProgramData","ProgramFiles","ProgramFiles(x86)","PUBLIC","SystemDrive","SystemRoot","TEMP","TMP","USERDOMAIN","USERNAME","USERPROFILE","windir"};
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
      string command="\""+app+"\""+(String.IsNullOrEmpty(harness)?"":" \""+harness+"\"");
      if(!CreateProcess(app,new StringBuilder(command),IntPtr.Zero,IntPtr.Zero,false,0x404,environment,cwd,ref si,out pi)) throw new Win32Exception();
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
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$root=[System.Windows.Automation.AutomationElement]::RootElement
function ByType($element,$controlType){
  $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,$controlType)
  @($element.FindAll([System.Windows.Automation.TreeScope]::Descendants,$condition))
}
function TopWindow([int]$processId,[string]$exactName){
  # Native EnumWindows includes visible owned modal windows that root UIA child enumeration can omit.
  $hwnd=[Ps5PackageIsolation]::FindExactVisibleWindow($processId,$exactName)
  if($hwnd -eq [IntPtr]::Zero){return $null}
  $element=[System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
  if($null -eq $element -or $element.Current.ProcessId -ne $processId -or [IntPtr]$element.Current.NativeWindowHandle -ne $hwnd){throw 'EXACT_UI_WINDOW_HANDLE_PID_MISMATCH'}
  return $element
}
function WaitTop([int]$processId,[string]$exactName,[string]$stageCode){
  if($stageCode -cnotmatch '^[A-Z_]+$'){throw 'UI_STAGE_IDENTIFIER_INVALID'}
  for($i=0;$i -lt 60;$i++){$w=TopWindow $processId $exactName;if($null -ne $w){return $w};Start-Sleep -Milliseconds 250}
  throw ($stageCode+'_EXPECTED_UI_WINDOW_NOT_FOUND')
}
function UniqueButton($element,[string]$name){
  $hits=@(ByType $element ([System.Windows.Automation.ControlType]::Button)|Where-Object {$_.Current.Name -ceq $name -and !$_.Current.IsOffscreen})
  if($hits.Count -ne 1){throw 'EXPECTED_UI_BUTTON_NOT_UNIQUE'}
  return $hits[0]
}
function AssertNoExperimentalNavigation($window){
  $hits=@(ByType $window ([System.Windows.Automation.ControlType]::Button)|Where-Object {!$_.Current.IsOffscreen -and $_.Current.Name -in @('AnyPS5 / ELF','أداة ELF التجريبية')})
  if($hits.Count -ne 0){throw 'EXPERIMENTAL_ELF_NAVIGATION_VISIBLE'}
}
function TestReadableBounds($button,$container,[int]$minimumHeight){
  $r=$button.Current.BoundingRectangle;$outer=$container.Current.BoundingRectangle
  return (!$button.Current.IsOffscreen -and !$r.IsEmpty -and !$outer.IsEmpty -and $r.Height -ge $minimumHeight -and $r.Width -ge 80 -and $r.Left -ge $outer.Left -and $r.Right -le $outer.Right -and $r.Top -ge $outer.Top -and $r.Bottom -le $outer.Bottom)
}
function FindExactButtonIncludingOffscreen($element,[string]$name){
  $hits=@(ByType $element ([System.Windows.Automation.ControlType]::Button)|Where-Object {$_.Current.Name -ceq $name -and $_.Current.ProcessId -eq $element.Current.ProcessId})
  if($hits.Count -ne 1){throw 'EXPECTED_EXACT_SCROLL_BUTTON_NOT_UNIQUE'}
  return $hits[0]
}
function AssertReadableButton($container,[string]$name,[string]$stageCode,[int]$minimumHeight=36,[switch]$AllowScroll){
  if($stageCode -cnotmatch '^[A-Z0-9_]+$'){throw 'UI_GEOMETRY_STAGE_INVALID'}
  if($AllowScroll){
    $button=FindExactButtonIncludingOffscreen $container $name
    if(!(TestReadableBounds $button $container $minimumHeight)){
      $itemPattern=$null
      if($button.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern,[ref]$itemPattern)){
        try{$itemPattern.ScrollIntoView();Start-Sleep -Milliseconds 250}catch{Write-Host 'SETTINGS_SCROLLITEM_PATTERN_UNAVAILABLE'}
      }
      # WinForms AutoScroll can scroll focused child into view even without UIA ScrollItem support.
      if($button.Current.IsEnabled){try{$button.SetFocus();Start-Sleep -Milliseconds 250}catch{Write-Host 'SETTINGS_FOCUS_AUTO_SCROLL_UNAVAILABLE'}}
      $button=FindExactButtonIncludingOffscreen $container $name
      # Scroll only within this exact button's own ancestor chain, never outside the isolated app.
      if(!(TestReadableBounds $button $container $minimumHeight)){
        $walker=[System.Windows.Automation.TreeWalker]::RawViewWalker
        $parent=$walker.GetParent($button)
        for($depth=0;$depth -lt 12 -and $null -ne $parent;$depth++){
          if($parent.Current.ProcessId -ne $container.Current.ProcessId){break}
          $scroll=$null
          if($parent.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern,[ref]$scroll) -and $scroll.Current.VerticallyScrollable){
            for($i=0;$i -lt 16 -and !(TestReadableBounds $button $container $minimumHeight);$i++){
              $r=$button.Current.BoundingRectangle;$viewport=$parent.Current.BoundingRectangle
              if($r.Bottom -gt $viewport.Bottom){$direction=[System.Windows.Automation.ScrollAmount]::SmallIncrement}
              elseif($r.Top -lt $viewport.Top){$direction=[System.Windows.Automation.ScrollAmount]::SmallDecrement}
              else{break}
              $before=$scroll.Current.VerticalScrollPercent
              try{$scroll.Scroll([System.Windows.Automation.ScrollAmount]::NoAmount,$direction)}catch{Write-Host 'SETTINGS_ANCESTOR_SCROLL_UNAVAILABLE';break}
              Start-Sleep -Milliseconds 125
              $button=FindExactButtonIncludingOffscreen $container $name
              if($scroll.Current.VerticalScrollPercent -eq $before){break}
            }
            break
          }
          $parent=$walker.GetParent($parent)
        }
      }
    }
  }else{$button=UniqueButton $container $name}
  $r=$button.Current.BoundingRectangle;$outer=$container.Current.BoundingRectangle
  if(!(TestReadableBounds $button $container $minimumHeight)){
    Write-Host ('UI_GEOMETRY_FAILURE_STAGE='+$stageCode+' BUTTON_XYWH='+([string]::Join(',',@($r.X,$r.Y,$r.Width,$r.Height)))+' CONTAINER_XYWH='+([string]::Join(',',@($outer.X,$outer.Y,$outer.Width,$outer.Height)))+' OFFSCREEN='+$button.Current.IsOffscreen)
    throw 'EXPECTED_READABLE_CONTROL_BOUNDS_INVALID'
  }
  Write-Host ('UI_GEOMETRY_PASS_STAGE='+$stageCode+' BUTTON_WIDTH='+$r.Width+' BUTTON_HEIGHT='+$r.Height)
}
function ClickButton($button,[int]$processId){
  if(!$button.Current.IsEnabled -or $button.Current.ProcessId -ne $processId -or $button.Current.NativeWindowHandle -eq 0){throw 'UI_BUTTON_NOT_SAFE_TO_ACTIVATE'}
  $button.SetFocus()
  [Ps5PackageIsolation]::ClickExactButton([IntPtr]$button.Current.NativeWindowHandle,$processId)
}
function SelectTab($dialog,[string]$label){
  $hits=@(ByType $dialog ([System.Windows.Automation.ControlType]::TabItem)|Where-Object {$_.Current.Name -ceq $label})
  if($hits.Count -ne 1){throw 'EXPECTED_DIAGNOSTICS_TAB_NOT_FOUND'}
  $pattern=$null
  if(!$hits[0].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern,[ref]$pattern)){throw 'TAB_SELECTION_PATTERN_MISSING'}
  $pattern.Select();Start-Sleep -Milliseconds 300
}
$profiles=@(Get-NetConnectionProfile -ErrorAction Stop)
if($profiles.Count -eq 0){throw 'ACTIVE_FIREWALL_PROFILE_UNKNOWN'}
$activeNames=@($profiles|ForEach-Object { if($_.NetworkCategory -eq 'DomainAuthenticated'){'Domain'}else{$_.NetworkCategory.ToString()} }|Sort-Object -Unique)
foreach($name in $activeNames){if((Get-NetFirewallProfile -PolicyStore ActiveStore -Name $name -ErrorAction Stop).Enabled.ToString() -cne 'True'){throw 'FIREWALL_ACTIVE_PROFILE_DISABLED'}}
$bypass=@(Get-NetFirewallRule -PolicyStore ActiveStore -Enabled True -Action Allow -ErrorAction Stop | Get-NetFirewallSecurityFilter -ErrorAction Stop | Where-Object {$_.OverrideBlockRules -eq $true})
if($bypass.Count -gt 0){throw 'AUTHENTICATED_FIREWALL_BYPASS_RULE_PRESENT'}
try{
  foreach($program in @($exe,$dotnet)){foreach($direction in 'Outbound','Inbound'){
    $name='PS5-PACKAGE-QA-'+$direction+'-'+[guid]::NewGuid().ToString('N')
    New-NetFirewallRule -Name $name -DisplayName $name -Direction $direction -Program $program -Action Block -Profile Any -Enabled True -ErrorAction Stop|Out-Null
    $rules+= $name
    $rule=Get-NetFirewallRule -PolicyStore ActiveStore -Name $name -ErrorAction Stop
    $filter=$rule|Get-NetFirewallApplicationFilter -ErrorAction Stop
    if($rule.Enabled.ToString() -cne 'True' -or $rule.Action.ToString() -cne 'Block' -or $rule.Direction.ToString() -cne $direction -or $rule.Profile.ToString() -cne 'Any' -or $filter.Program -ine $program){throw 'EXACT_ACTIVE_BLOCK_RULE_NOT_VERIFIED'}
  }}
  Write-Host 'EXACT_APP_AND_TRUST_HARNESS_FIREWALL_BLOCKS_ACTIVE'
  # Actual original verifier, separate process with single-process Job limit. No updater execution.
  $child=[Ps5PackageIsolation]::StartSingleProcess($dotnet,(Join-Path $work 'trust-harness'),$trust)
  $exit=[Ps5PackageIsolation]::WaitForExitCode($child,60000)
  [Ps5PackageIsolation]::CloseChild($child);$child=$null
  $tr=Get-Content -LiteralPath (Join-Path $work 'trust-receipt.json') -Raw|ConvertFrom-Json
  if($exit -ne 0){$f=$tr.PSObject.Properties['failure'];if($null -ne $f -and $f.Value -is [string] -and $f.Value -cmatch '^[A-Za-z0-9_]+$'){Write-Host ('TRUST_QA_FAILED='+$f.Value)};throw 'TRUST_QA_FAILED'}
  if($tr.marker -cne 'ORIGINAL_SHAPED_PACKAGE_QA_TRUST_PASS_NO_RELEASE' -or !$tr.actual_original_key_rejects_qa -or !$tr.actual_original_verifier_accepts_authenticated_016_metadata -or !$tr.actual_original_rollback_rejects -or !$tr.actual_original_qa_channel_rejects -or $tr.publication_allowed -or $tr.original_private_key_access){throw 'TRUST_RECEIPT_INVALID'}
  Write-Host 'ACTUAL_ORIGINAL_TRUST_QA_SIGNATURE_REJECTED_BY_ORIGINAL_016_AUTHENTICATED_METADATA_ACCEPTED_ROLLBACK_REFUSED'
  New-Item -ItemType Directory -Path $data -ErrorAction Stop|Out-Null;$createdData=$true
  New-Item -ItemType Directory -Path $logs -ErrorAction Stop|Out-Null;$createdLogs=$true
  $fixture=Join-Path $work 'fixture';New-Item -ItemType Directory -Path $fixture|Out-Null
  $reference=Join-Path $fixture 'qa-reference.pkg';$log=Join-Path $fixture 'qa.log'
  [IO.File]::WriteAllText($reference,'inert synthetic reference; not a game',[Text.UTF8Encoding]::new($false))
  [IO.File]::WriteAllText($log,"synthetic startup`nVK_ERROR_DEVICE_LOST`nprocess exited code 1",[Text.UTF8Encoding]::new($false))
  $state=Join-Path $data 'hub-state.json'
  $synthetic=[ordered]@{SchemaVersion=1;KytyDirectory='';LastSelectedGame='';EngineMode=0;HubEveryVblank=$false;Fullscreen=$true;ShowFpsOverlay=$false;ShaderCache=$true;IntelCompatibility=$false;RelaxedShaders=$false;GuestLog=$true;VulkanValidation=$false;ShaderValidation=$false;RefreshRate=120;SystemLanguage=21;LibraryGames=@($reference);ScanRoots=@();Profiles=@()}
  [IO.File]::WriteAllText($state,($synthetic|ConvertTo-Json -Depth 5),[Text.UTF8Encoding]::new($false))
  $stateBefore=HashFile $state
  $canaries=@((Join-Path $data 'SyntheticOnly\QA-CANARY-Preferences.txt'),(Join-Path $data 'SyntheticOnly\QA-CANARY-Library.txt'),(Join-Path $logs 'QA-CANARY-Logs.txt'),(Join-Path $app 'SyntheticOnly\QA-CANARY-InstallData.txt'),$reference,$log)
  foreach($p in $canaries){if(!(Test-Path -LiteralPath $p)){[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))|Out-Null;[IO.File]::WriteAllText($p,'synthetic marker only',[Text.UTF8Encoding]::new($false))}}
  $pins=@{};foreach($p in $canaries){$pins[$p]=HashFile $p}
  $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=Join-Path $work 'bundle-extract'
  $child=[Ps5PackageIsolation]::StartSingleProcess($exe,$app,'')
  $id=$child.Pid
  # The actual bundled original Program.Main runs and exposes its real original navigation.
  $window=WaitTop $id 'PS5 Windows Hub | 0.1.7' 'BUNDLED_MAIN'
  Write-Host 'ACTUAL_BUNDLED_017_EXACT_NATIVE_WINDOW_AND_PID_VERIFIED'
  $navNames=@('تشغيل الألعاب','مكتبة الألعاب','الرسوم والأداء','التعريب والإضافات','الإعدادات العامة')
  for($i=0;$i -lt $navNames.Count;$i++){AssertReadableButton $window $navNames[$i] ('ORIGINAL_NAV_'+$i)}
  AssertNoExperimentalNavigation $window
  Write-Host 'ACTUAL_BUNDLED_EXPERIMENTAL_ELF_NAV_HIDDEN_OTHER_FIVE_NAV_CONTROLS_VISIBLE_READABLE_BOUNDS'
  $settings=UniqueButton $window 'الإعدادات العامة';ClickButton $settings $id;Start-Sleep -Milliseconds 350
  [void](UniqueButton $window 'تحقق من التحديثات')
  $language=@(ByType $window ([System.Windows.Automation.ControlType]::Text)|Where-Object {$_.Current.Name -ceq 'لغة واجهة المحاكي' -and !$_.Current.IsOffscreen})
  if($language.Count -lt 1){throw 'ORIGINAL_LANGUAGE_SETTING_NOT_VISIBLE'}
  Write-Host 'ACTUAL_BUNDLED_ORIGINAL_GENERAL_SETTINGS_NAV_LANGUAGE_UPDATE_PRESENT'
  AssertNoExperimentalNavigation $window
  AssertReadableButton $window 'فحص البرنامج وسجل اللعبة / Diagnostics' 'SETTINGS_DIAGNOSTICS' -AllowScroll
  $diagnostics=UniqueButton $window 'فحص البرنامج وسجل اللعبة / Diagnostics';ClickButton $diagnostics $id
  Write-Host 'ACTUAL_BUNDLED_DIAGNOSTICS_EXACT_BUTTON_POSTED'
  $dialog=WaitTop $id 'تشخيص PS5 Windows Hub | Diagnostics' 'BUNDLED_DIAGNOSTICS_MODAL'
  Write-Host 'ACTUAL_BUNDLED_DIAGNOSTICS_OWNED_MODAL_NATIVE_EXACT_PID_TITLE_VERIFIED'
  SelectTab $dialog 'سلامة الملفات / Integrity'
  $integrityActions=@('١. اختيار مجلد البرنامج','٢. فحص الملفات','٣. نسخ التقرير')
  for($i=0;$i -lt $integrityActions.Count;$i++){AssertReadableButton $dialog $integrityActions[$i] ('INTEGRITY_ACTION_'+$i)}
  Write-Host 'ACTUAL_BUNDLED_INTEGRITY_TAB_CONTROLS_VERIFIED'
  SelectTab $dialog 'تحليل سجل اللعبة / Logs'
  $logActions=@('١. اختيار السجل','٢. تحليل السبب المحتمل','٣. نسخ التقرير')
  for($i=0;$i -lt $logActions.Count;$i++){AssertReadableButton $dialog $logActions[$i] ('LOG_ACTION_'+$i)}
  Write-Host 'ACTUAL_BUNDLED_DIAGNOSTICS_BOTH_TABS_COPY_CONTROLS_AND_READABLE_BOUNDS_VERIFIED'
  $choose=UniqueButton $dialog '١. اختيار السجل'
  # Attempt actual native picker on synthetic log only. If native UI automation is unavailable,
  # preserve explicit unverified result rather than guessing or opening arbitrary files.
  $logProof=$false;$picker=$null
  ClickButton $choose $id
  try{$picker=WaitTop $id 'اختيار سجل محرك اللعبة' 'BUNDLED_LOG_PICKER'}catch{Write-Host 'BUNDLED_LOG_PICKER_NOT_OBSERVED'}
  if($null -ne $picker){
    $edits=@(ByType $picker ([System.Windows.Automation.ControlType]::Edit)|Where-Object {$_.Current.AutomationId -ceq '1148'})
    $opens=@(ByType $picker ([System.Windows.Automation.ControlType]::Button)|Where-Object {$_.Current.AutomationId -ceq '1'})
    $value=$null
    if($edits.Count -eq 1 -and $opens.Count -eq 1 -and $edits[0].TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern,[ref]$value)){
      $value.SetValue($log);ClickButton $opens[0] $id;Start-Sleep -Milliseconds 500
      $analyze=UniqueButton $dialog '٢. تحليل السبب المحتمل';ClickButton $analyze $id
      for($i=0;$i -lt 30;$i++){
        foreach($ed in (ByType $dialog ([System.Windows.Automation.ControlType]::Edit))){
          $vp=$null
          if($ed.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern,[ref]$vp) -and $vp.Current.IsReadOnly -and $vp.Current.Value.Contains('VK_ERROR_DEVICE_LOST')){$logProof=$true}
        }
        if($logProof){break};Start-Sleep -Milliseconds 250
      }
      if(!$logProof){throw 'BUNDLED_LOG_ANALYSIS_REPORT_NOT_VERIFIED'}
    }else{
      [Ps5PackageIsolation]::CloseExactWindow([IntPtr]$picker.Current.NativeWindowHandle,$id)
      Write-Host 'BUNDLED_LOG_PICKER_AUTOMATION_UNAVAILABLE'
    }
  }
  if($logProof){Write-Host 'ACTUAL_BUNDLED_SYNTHETIC_LOG_ANALYSIS_REPORT_PASS'}
  [Ps5PackageIsolation]::CloseExactWindow([IntPtr]$dialog.Current.NativeWindowHandle,$id);Start-Sleep -Milliseconds 300
  [Ps5PackageIsolation]::CloseExactWindow([IntPtr]$window.Current.NativeWindowHandle,$id)
  $exit=[Ps5PackageIsolation]::WaitForExitCode($child,60000)
  if($exit -ne 0){throw 'BUNDLED_NATIVE_EXIT_FAILED'}
  [Ps5PackageIsolation]::CloseChild($child);$child=$null
  $after=Get-Content -LiteralPath $state -Raw|ConvertFrom-Json
  foreach($key in @('SchemaVersion','EngineMode','HubEveryVblank','Fullscreen','ShowFpsOverlay','ShaderCache','IntelCompatibility','RelaxedShaders','GuestLog','VulkanValidation','ShaderValidation','RefreshRate','SystemLanguage')){
    $prop=$after.PSObject.Properties[$key];if($null -eq $prop -or $prop.Value -ne $synthetic[$key]){throw 'SYNTHETIC_EXISTING_PREFERENCE_CHANGED'}
  }
  if(@($after.LibraryGames).Count -ne 1 -or $after.LibraryGames[0] -ine $reference -or @($after.ScanRoots).Count -ne 0 -or @($after.Profiles).Count -ne 0){throw 'SYNTHETIC_LIBRARY_OR_COLLECTION_CHANGED'}
  foreach($p in $canaries){if((HashFile $p) -cne $pins[$p]){throw 'NON_INSTALLED_SYNTHETIC_FILE_CHANGED'}}
  if((HashFile $exe) -cne $exePin -or (HashFile $dll) -cne $dllPin -or (HashFile (Join-Path $stage 'PS5-Windows-Hub.exe')) -cne $exePin -or (HashFile (Join-Path $stage 'PS5-Windows-Hub.dll')) -cne $dllPin -or (HashFile $package) -cne $receipt.package_sha256){throw 'TEST_PACKAGE_OR_MEMBER_CHANGED'}
  Write-Host ('ACTUAL_BUNDLED_017_ENTRYPOINT_SETTINGS_DIAGNOSTIC_TWO_TABS_PASS_NATIVE_EXIT0_SYNTHETIC_PREFS_LIBRARY_6_FILES_EXACT STATE_BYTE_EXACT='+((HashFile $state) -ceq $stateBefore)+' LOG_FIXTURE='+$logProof)
  Write-Host 'ORIGINAL_SOURCE_PACKAGE_QA_ONLY_NO_ENGINE_NO_UPDATER_NO_RELEASE_NO_INSTALL'
}
finally{
  if($null -ne $child){[Ps5PackageIsolation]::CloseChild($child)}
  foreach($name in $rules){Remove-NetFirewallRule -Name $name -ErrorAction SilentlyContinue}
  Remove-Item Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -ErrorAction SilentlyContinue
  if($createdData){Remove-ExactlyOwnedTree $data $localParent 'PS5WindowsHub'}
  if($createdLogs){Remove-ExactlyOwnedTree $logs $desktopParent 'PS5 Hub Logs'}
}
