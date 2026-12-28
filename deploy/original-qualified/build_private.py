#!/usr/bin/env python3
"""Build a privately delivered, reviewed original launcher source archive.
Disabled: invoked only by a future separately qualified protected-main workflow.
No signing, transport, artifact upload, source logging, or production mutation.
Inputs: exact intent; exact ZIP of the reviewed private Core tree; pinned runtime
packs and installed historical SDK. Output: unsigned package in private runner
scratch and build receipt (isolated_app_acceptance remains false).
"""
import importlib.util
import io
import json
import os
import pathlib
import re
import shutil
import stat
import subprocess
import sys
import zipfile

from qualify import parse, sha, need, shape, version, hexpin, file_pin, MAX_PACKAGE

ROOT = pathlib.Path(__file__).resolve().parents[2]
QA = ROOT / "qa" / "ps5-original-package"
spec = importlib.util.spec_from_file_location("original_packager", QA/"package.py")
old = importlib.util.module_from_spec(spec)
spec.loader.exec_module(old)
CORE_SHA = old.CORE_SHA
DESKTOP_SHA = old.DESKTOP_SHA
HOST_SHA = old.HOST_SHA
MAX_SOURCE = 4 * 1024**2
SOURCE_MAX = 512 * 1024


def gate(intent):
    shape(intent, "schema builder_commit core_commit core_tree source_archive_sha256 version previous_manifest_sha256 previous_version release_notes workflow_id")
    need(intent["schema"] == "ps5-original-release-intent-v1" and
         version(intent["version"]) > version(intent["previous_version"]), "RELEASE_INTENT")
    for f in ("builder_commit","core_commit","core_tree"):
        need(hexpin(intent[f],40), "COMMIT_PIN")
    need(hexpin(intent["source_archive_sha256"]), "SOURCE_PIN")
    env = {"GITHUB_ACTIONS":"true","GITHUB_REPOSITORY":"loudply0-eng/PS5-Windows-Hub-Builder",
           "GITHUB_REPOSITORY_ID":"1469726932","GITHUB_REPOSITORY_OWNER_ID":"277810005",
           "GITHUB_ACTOR":"loudply0-eng","GITHUB_ACTOR_ID":"277810005",
           "GITHUB_TRIGGERING_ACTOR":"loudply0-eng","GITHUB_REF":"refs/heads/main",
           "GITHUB_REF_PROTECTED":"true","GITHUB_EVENT_NAME":"workflow_dispatch",
           "GITHUB_RUN_ATTEMPT":"1","RUNNER_OS":"Windows","GITHUB_SHA":intent["builder_commit"]}
    need(all(os.environ.get(k)==v for k,v in env.items()),"PROTECTED_OWNER_BUILD_ONLY")
    cs = subprocess.check_output(["git","rev-parse","HEAD"], cwd=ROOT, timeout=10).decode("ascii").strip()
    need(cs == intent["builder_commit"],"PUBLIC_CHECKOUT_PIN")


def exact_source(raw, project, desired):
    """Only C# source in the historical launcher layout, no executable/build hooks."""
    seen=set()
    pins={}
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        entries=z.infolist()
        need(32<=len(entries)<=256,"SOURCE_MEMBER_COUNT")
        for e in entries:
            p=e.filename
            need(re.fullmatch(r"Source/(?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_.-]+\.cs",p)
                 and all(x not in ('.','..') for x in p.split('/'))
                 and p.lower() not in seen and not e.is_dir() and not e.flag_bits&1
                 and (e.external_attr>>16)&0xf000 in (0,stat.S_IFREG)
                 and 0<e.file_size<=SOURCE_MAX,"SOURCE_ENTRY_SCOPE")
            # Refuse Windows device names and paths ending in dots/spaces.
            parts=p.split("/")
            need(all(a.rstrip(". ")==a and a.split(".")[0].upper() not in
                     {"CON","PRN","AUX","NUL",*("COM"+str(i) for i in range(1,10)),*("LPT"+str(i) for i in range(1,10))}
                     for a in parts),"WINDOWS_PATH")
            seen.add(p.lower())
            b=z.read(e)
            need(len(b)==e.file_size,"SOURCE_SIZE")
            pins[p]=sha(b)
            dst=project.joinpath(*parts)
            dst.parent.mkdir(parents=True,exist_ok=True)
            with dst.open("xb") as f:f.write(b)
    must={"Source/Properties/AssemblyInfo.cs","Source/PS5WindowsHub/MainForm.cs",
          "Source/PS5WindowsHub/UpdateTrust.cs","Source/PS5WindowsHub/SignedUpdateManifest.cs",
          "Source/PS5WindowsHub/UpdateCoordinator.cs","Source/PS5WindowsHub/UpdateHelperLauncher.cs",
          "Source/PS5WindowsHub/SafeUpdateArchiveExtractor.cs","Source/PS5WindowsHub/VerifiedUpdateDownloader.cs"}
    need(must.issubset(pins),"ORIGINAL_SOURCE_COMPONENTS_MISSING")
    asm=(project/"Source/Properties/AssemblyInfo.cs").read_bytes()
    # Exact canonical version attributes were already part of the reviewed source.
    for attr in (b"AssemblyVersion",b"AssemblyFileVersion",b"AssemblyInformationalVersion"):
        match=re.findall(rb"\b"+attr+rb'\s*\(\s*"([^"]+)"\s*\)',asm)
        need(len(match)==1 and match[0] in (desired.encode(),(desired+".0").encode()),"ASSEMBLY_VERSION_PIN")
    return pins


def build(intent_path, source_path, feed, output):
    ip=pathlib.Path(intent_path)
    need(file_pin(ip,8192)[0]<=8192,"INTENT_FILE")
    raw=ip.read_bytes()
    intent=parse(raw,8192);gate(intent)
    temp=pathlib.Path(os.environ["RUNNER_TEMP"]).resolve(strict=True)
    for p in (intent_path,source_path,feed):
        q=pathlib.Path(p)
        need(q.is_absolute() and q.resolve(strict=True)==q and temp in q.parents,"PRIVATE_INPUT_SCOPE")
    out=pathlib.Path(output)
    need(out.is_absolute() and out.name=="ps5-original-qualified-"+os.environ["GITHUB_RUN_ID"]
         and out.parent==temp and not out.exists(),"RUN_OWNED_OUTPUT_SCOPE")
    source_path=pathlib.Path(source_path)
    need(file_pin(source_path,MAX_SOURCE)[1]==intent["source_archive_sha256"],"SOURCE_ARCHIVE_PIN")
    src=source_path.read_bytes()
    need(sha(src)==intent["source_archive_sha256"],"SOURCE_CHANGED")
    sdk=pathlib.Path(os.environ["DOTNET_ROOT"])
    core=pathlib.Path(feed)/"Microsoft.NETCore.App.Runtime.win-x64.8.0.34.nupkg"
    desktop=pathlib.Path(feed)/"Microsoft.WindowsDesktop.App.Runtime.win-x64.8.0.34.nupkg"
    host=sdk/"packs/Microsoft.NETCore.App.Host.win-x64/8.0.34/runtimes/win-x64/native/singlefilehost.exe"
    for p,h in ((core,CORE_SHA),(desktop,DESKTOP_SHA),(host,HOST_SHA)):
        need(file_pin(p,MAX_PACKAGE)[1]==h,"PINNED_RUNTIME_PACK_OR_HOST_MISMATCH")
    dotnet=sdk/"dotnet.exe"
    need(dotnet.is_file() and (sdk/"sdk/8.0.428/Roslyn/bincore/csc.dll").is_file(),"PINNED_SDK")
    out.mkdir()
    with (out/"owner.json").open("x",encoding="ascii") as f:
        json.dump({"run_id":os.environ["GITHUB_RUN_ID"],"run_attempt":"1"},f)
    project=out/"project";project.mkdir()
    (project/"nuget").mkdir()
    for p,h in ((core,CORE_SHA),(desktop,DESKTOP_SHA)):
        dest=project/"nuget"/p.name
        shutil.copyfile(p,dest)
        need(file_pin(dest,MAX_PACKAGE)[1]==h,"LOCAL_RUNTIME_PACK_PIN")
    pins=exact_source(src,project,intent["version"]);del src
    with (project/"global.json").open("x",encoding="ascii") as f:
        json.dump({"sdk":{"version":"8.0.428","rollForward":"disable","allowPrerelease":False}},f)
    for name in ("PS5-Windows-Hub.csproj","Directory.Build.targets","NuGet.Config"):
        shutil.copyfile(QA/name,project/name)
    # No inherited source retrieval / artifact / signer credentials reach compiler.
    allow={"SystemRoot","windir","SystemDrive","ComSpec","ProgramFiles","ProgramFiles(x86)",
           "ProgramData","USERPROFILE","LOCALAPPDATA","APPDATA","TEMP","TMP","DOTNET_ROOT",
           "PROCESSOR_ARCHITECTURE","NUMBER_OF_PROCESSORS"}
    env={k:v for k,v in os.environ.items() if k in allow}
    env.update(PATH=str(sdk)+";"+os.environ["SystemRoot"]+"\\System32",
        DOTNET_CLI_HOME=str(out/"dotnet-home"),NUGET_PACKAGES=str(out/"nuget-cache"),
        DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",DOTNET_NOLOGO="1")
    publish=out/"publish"
    argv=[str(dotnet),"publish",str(project/"PS5-Windows-Hub.csproj"),"-c","Release","-r","win-x64",
          "--self-contained","true","--configfile",str(project/"NuGet.Config"),"-o",str(publish),
          "-p:TargetLatestRuntimePatch=true","-p:RuntimeFrameworkVersion=8.0.34","-p:UseAppHost=true",
          "-p:PublishSingleFile=true","-p:EnableSingleFileAnalyzer=false","-p:PublishTrimmed=false",
          "-p:IncludeNativeLibrariesForSelfExtract=true","-p:EnableCompressionInSingleFile=true",
          "-p:DebugType=none","-p:ContinuousIntegrationBuild=true","-p:Deterministic=true",
          "-p:PathMap="+str(project)+"=/_/ps5","--nologo"]
    # Reviewed private source is compiled, not invoked by this tool. No source logs.
    result=subprocess.run(argv,cwd=project,env=env,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=240)
    need(result.returncode==0,"PINNED_ORIGINAL_BUILD_FAILED")
    actual={p.relative_to(project).as_posix():sha(p.read_bytes()) for p in (project/"Source").rglob("*.cs")}
    need(actual==pins,"SOURCE_CHANGED_DURING_COMPILER")
    exe=(publish/"PS5-Windows-Hub.exe").read_bytes()
    dll=(project/"bin/Release/net8.0-windows7.0/win-x64/PS5-Windows-Hub.dll").read_bytes()
    inner,_=old.embedded(exe)
    need(inner==dll,"BUNDLE_SIDECAR_MISMATCH")
    members={"PS5-Windows-Hub.exe":exe,"PS5-Windows-Hub.dll":dll}
    pkg=out/("PS5-Windows-Hub-"+intent["version"]+".zip")
    with zipfile.ZipFile(pkg,"x",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
        for name,body in members.items():
            entry=zipfile.ZipInfo(name,(2026,12,14,0,0,0));entry.create_system=3;entry.external_attr=(stat.S_IFREG|0o644)<<16
            z.writestr(entry,body,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
    n,h=file_pin(pkg,MAX_PACKAGE)
    receipt={"schema":"ps5-original-qualified-build-v1","intent_sha256":sha(raw),
             "run_id":int(os.environ["GITHUB_RUN_ID"]),"run_attempt":1,"package_bytes":n,"package_sha256":h,
             "members":{k:{"size":len(v),"sha256":sha(v)} for k,v in members.items()},
             "embedded_dll_exact":True,"isolated_app_acceptance":False}
    for k in ("builder_commit","core_commit","core_tree","source_archive_sha256","version"):
        receipt[k]=intent[k]
    with (out/"build-receipt.json").open("x",encoding="utf-8") as f:
        json.dump(receipt,f,separators=(",",":"))
    print("UNSIGNED_PRIVATE_BUILD_RECEIPT_ONLY_NO_QUALIFICATION")
    # Future workflow MUST scrub the entire run-owned tree in always-cleanup.
    # Must separately prove isolated current-update acceptance before encryption.


if __name__=="__main__":
    try:
        need(len(sys.argv)==5,"ARGUMENT_COUNT")
        build(*sys.argv[1:])
    except Exception as exc:
        print("FAIL_CLOSED "+(str(exc) if isinstance(exc,ValueError) and re.fullmatch(r"[A-Z0-9_]+",str(exc)) else type(exc).__name__))
        sys.exit(1)
