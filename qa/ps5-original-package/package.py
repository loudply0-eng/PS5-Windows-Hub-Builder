import base64,collections,hashlib,io,json,ntpath,os,pathlib,re,shutil,struct,subprocess,sys,zipfile,zlib,stat,importlib.util

HERE=pathlib.Path(__file__).resolve().parent
SIBLING=HERE.parent/"ps5-original-oneoff"
spec=importlib.util.spec_from_file_location("original_qa_scope",SIBLING/"compile.py")
scope=importlib.util.module_from_spec(spec);spec.loader.exec_module(scope)
SECRET_NAMES=["PS5_QA_20261226_017_PKG_SRC_"+x for x in "ABCD"]
CORE_SHA="8924cfef40729b5e5eb75112146626c0b81e45d29436917d32c311c3f795d205"
DESKTOP_SHA="3f522c10d9fd93f42035bfb9ad8ee8300ad8b634c5d00e409bff99dfbcec548f"
HOST_SHA="5b9e9f32e07aca8c2ddb81cbad18d93e9574079d21e840e16ffa06a4aaa0a541"
ASSEM016_SHA="f0e21419cfed09603f7b09893f70e1aa1e42ad6e6bc942533c26b27c5c807bb7"
ASSEM017_SHA="3eab7bdfbf2c1ced4f560f5e0b6a6882e6c77cc7b5929bedad5cb37954703108"
MARKER=bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
def sha(b):return hashlib.sha256(b).hexdigest()
def fail(code):raise RuntimeError(code)
def embedded(exe):
    if exe[:2]!=b'MZ':fail("BUNDLE_PE_INVALID")
    pe,=struct.unpack_from("<I",exe,0x3c)
    if exe[pe:pe+6]!=b'PE\0\0\x64\x86':fail("BUNDLE_NOT_WIN_X64")
    at=exe.find(MARKER)
    if at<8 or exe.find(MARKER,at+32)>=0:fail("BUNDLE_MARKER_INVALID")
    off,=struct.unpack_from("<Q",exe,at-8)
    if not at<off<len(exe):fail("BUNDLE_OFFSET_INVALID")
    stream=io.BytesIO(exe[off:])
    def read(fmt):return struct.unpack(fmt,stream.read(struct.calcsize(fmt)))
    def string():
        size=0
        for shift in range(0,35,7):
            n,=read("B");size|=(n&127)<<shift
            if not n&128 and 0<size<=1024:
                b=stream.read(size)
                if len(b)==size:return b.decode("utf-8")
                break
        fail("BUNDLE_STRING_INVALID")
    major,minor,count=read("<IIi")
    if (major,minor)!=(6,0) or not 1<=count<=500:fail("BUNDLE_VERSION_INVALID")
    string();read("<qqqqQ");entries={}
    for _ in range(count):
        start,size,compressed,kind=read("<qqqB");name=string()
        if name in entries or start<1 or size<0 or compressed<0 or start+(compressed or size)>off:fail("BUNDLE_ENTRY_INVALID")
        entries[name]=(start,size,compressed,kind)
    required={"PS5-Windows-Hub.dll","System.Private.CoreLib.dll","System.Windows.Forms.dll","PS5-Windows-Hub.runtimeconfig.json"}
    if not required.issubset(entries):fail("BUNDLE_REQUIRED_RUNTIME_MISSING")
    start,size,compressed,kind=entries["PS5-Windows-Hub.dll"]
    if kind!=1 or not 0<size<2**20:fail("BUNDLE_MANAGED_ENTRY_INVALID")
    region=exe[start:start+(compressed or size)]
    if compressed:
        d=zlib.decompressobj(-15);region=d.decompress(region,size+1)
        if not d.eof or d.unused_data:fail("BUNDLE_COMPRESSION_INVALID")
    if len(region)!=size:fail("BUNDLE_SIZE_INVALID")
    return region,len(entries)

def main():
    if os.environ.get("GITHUB_ACTIONS")!="true" or os.environ.get("GITHUB_REPOSITORY")!="loudply0-eng/PS5-Windows-Hub-Builder" or os.environ.get("GITHUB_REF")!="refs/heads/main":fail("RUNNER_SCOPE_REFUSED")
    chunks=[os.environ.pop(n,"") for n in SECRET_NAMES]
    if any(len(x)!=27891 for x in chunks):fail("SOURCE_CHUNK_LENGTH_MISMATCH")
    raw=base64.b64decode("".join(chunks),validate=True);del chunks
    if len(raw)!=83671 or sha(raw)!=scope.NEST_SHA:fail("SOURCE_ARCHIVE_PIN_MISMATCH")
    runner_temp=scope.physical_dir(pathlib.Path(os.environ["RUNNER_TEMP"]))
    work=scope.physical_dir(runner_temp/"ps5-original-source-oneoff-20261226")
    marker=json.loads((work/"qa-owned-marker.json").read_text())
    if marker!={"run_id":os.environ["GITHUB_RUN_ID"],"run_attempt":os.environ["GITHUB_RUN_ATTEMPT"]}:fail("RUN_OWNED_ROOT_MISMATCH")
    project=scope.physical_dir(work/"project");nuget=scope.physical_dir(project/"nuget")
    root=pathlib.Path(os.environ.get("DOTNET_ROOT",r"C:\Program Files\dotnet"))
    dotnet=root/"dotnet.exe";csc=root/"sdk"/"8.0.428"/"Roslyn"/"bincore"/"csc.dll"
    host=root/"packs"/"Microsoft.NETCore.App.Host.win-x64"/"8.0.34"/"runtimes"/"win-x64"/"native"/"singlefilehost.exe"
    for p,pin in [(nuget/"Microsoft.NETCore.App.Runtime.win-x64.8.0.34.nupkg",CORE_SHA),(nuget/"Microsoft.WindowsDesktop.App.Runtime.win-x64.8.0.34.nupkg",DESKTOP_SHA),(host,HOST_SHA)]:
        if not p.is_file() or sha(p.read_bytes())!=pin:fail("PINNED_RUNTIME_PACK_OR_HOST_MISMATCH")
    if not dotnet.is_file() or not csc.is_file():fail("PINNED_SDK_NOT_INSTALLED")
    source=project/"Source"
    if source.exists():fail("SOURCE_ROOT_EXISTS")
    source.mkdir()
    try:
        originals={}
        with zipfile.ZipFile(io.BytesIO(raw)) as z:
            infos=z.infolist();names=[i.filename for i in infos]
            if len(names)!=34 or len(set(names))!=34 or sum(n.endswith(".cs") for n in names)!=32 or set(n for n in names if not n.endswith(".cs"))!={"Build-015.rsp","Build-016.rsp"}:fail("SOURCE_INVENTORY_MISMATCH")
            rsp=z.read("Build-016.rsp")
            if len(rsp)!=24727 or sha(rsp)!=scope.RSP_SHA:fail("RESPONSE_PIN_MISMATCH")
            for info in infos:
                if not info.filename.endswith(".cs"):continue
                parts=info.filename.split("/")
                if parts[0]!="Source" or any(p in ("",".","..") for p in parts) or ":" in info.filename or "\\" in info.filename or info.file_size>200000 or (info.external_attr>>16)&0xf000 not in (0,0x8000):fail("SOURCE_MEMBER_PATH_REJECTED")
                data=z.read(info);dest=project.joinpath(*parts);dest.parent.mkdir(exist_ok=True,parents=True);dest.write_bytes(data)
                originals[info.filename]=sha(data)
        del raw
        main=source/"PS5WindowsHub"/"MainForm.cs"
        main_data=main.read_bytes()
        if len(main_data)!=135666 or sha(main_data)!=scope.MAIN_SHA:fail("MAINFORM_PIN_MISMATCH")
        matches=[l for l in main_data.splitlines(keepends=True) if sha(l.strip())==scope.ANCHOR_HASH]
        if len(matches)!=1:fail("SETTINGS_ANCHOR_COUNT_MISMATCH")
        orig=matches[0];newline=b"\r\n" if orig.endswith(b"\r\n") else b"\n";indent=orig[:len(orig)-len(orig.lstrip(b" \t"))]
        patched=main_data.replace(orig,orig+indent+scope.NEW_CALL+newline,1)
        if len(patched)!=135739 or sha(patched)!=scope.CANDIDATE_SHA or patched.replace(indent+scope.NEW_CALL+newline,b"",1)!=main_data:fail("TARGETED_TRANSFORM_MISMATCH")
        # Hide only the explicitly unwanted experimental navigation entry; keep its actual page,
        # ordinary game/engine routes, original settings, language and all original source methods.
        hide_anchor=[line for line in patched.splitlines(keepends=True) if sha(line.strip())=="4e6c40f16284e5ee3b742a9a59c66047c00e146c63225845470672ab37c4be9f"]
        if len(hide_anchor)!=1:fail("EXPERIMENTAL_NAV_ANCHOR_NOT_UNIQUE")
        hide_line=hide_anchor[0]
        hide_indent=hide_line[:len(hide_line)-len(hide_line.lstrip(b" \t"))]
        hide_newline=b"\r\n" if hide_line.endswith(b"\r\n") else b"\n"
        hide_delta=hide_indent+b"dashboardButtons[1].Visible = false;"+hide_newline+hide_indent+b"dashboardButtons[1].TabStop = false;"+hide_newline
        final=patched.replace(hide_line,hide_line+hide_delta,1)
        if len(hide_delta)!=80 or len(final)!=135819 or sha(final)!="bf5c1ba65c6a962f6a3ae3c3bc43afbbe4c50c498cf36bd3372a21fec25b13f4" or final.replace(hide_delta,b"",1)!=patched:fail("EXPERIMENTAL_NAV_ONLY_DELTA_MISMATCH")
        main.write_bytes(final)
        asm=source/"Properties"/"AssemblyInfo.cs";old=asm.read_bytes()
        if len(old)!=664 or sha(old)!=ASSEM016_SHA or old.count(b"0.1.6")!=3:fail("ASSEMBLY_METADATA_PIN_MISMATCH")
        new=old.replace(b"0.1.6",b"0.1.7")
        if len(new)!=664 or sha(new)!=ASSEM017_SHA or new.replace(b"0.1.7",b"0.1.6")!=old:fail("ASSEMBLY_METADATA_TRANSFORM_MISMATCH")
        asm.write_bytes(new)
        adapter_files=sorted((SIBLING/"adapter").glob("*.cs"))
        if len(adapter_files)!=4:fail("ADAPTER_INPUT_COUNT")
        for p in adapter_files:
            dest=source/"PS5WindowsHub"/p.name
            if dest.exists():fail("ADAPTER_NAME_COLLISION")
            shutil.copyfile(p,dest)
        current={p.relative_to(project).as_posix():sha(p.read_bytes()) for p in source.rglob("*.cs")}
        changed={n for n,h in originals.items() if current.get(n)!=h};added=set(current)-set(originals)
        if changed!={"Source/PS5WindowsHub/MainForm.cs","Source/Properties/AssemblyInfo.cs"} or len(added)!=4 or len(current)!=36:
            fail("UNEXPECTED_SOURCE_DELTA")
        print("SOURCE_DELTA_VERIFIED_32_ORIGINAL_30_UNCHANGED_MAINFORM73_DIAGNOSTICS80_NAV_HIDE_VERSION_ONLY_4_BENIGN_ADDITIONS",flush=True)
        for name in ("PS5-Windows-Hub.csproj","Directory.Build.targets","NuGet.Config"):
            shutil.copyfile(HERE/name,project/name)
        publish=work/"publish";publish.mkdir()
        # Official runtime packages were fetched and pinned before source-only environment transfer.
        # Local NuGet config restricts restore to their verified scratch feed; never print compiler logs.
        safe_env={k:v for k,v in os.environ.items() if k not in SECRET_NAMES}
        safe_env.update(DOTNET_CLI_HOME=str(work/"dotnet-home"),NUGET_PACKAGES=str(work/"nuget-cache"),DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1",DOTNET_NOLOGO="1")
        args=[str(dotnet),"publish",str(project/"PS5-Windows-Hub.csproj"),"-c","Release","-r","win-x64","--self-contained","true","--configfile",str(project/"NuGet.Config"),"-o",str(publish),
              "-p:TargetLatestRuntimePatch=true","-p:RuntimeFrameworkVersion=8.0.34","-p:UseAppHost=true","-p:PublishSingleFile=true","-p:EnableSingleFileAnalyzer=false","-p:PublishTrimmed=false","-p:IncludeNativeLibrariesForSelfExtract=true","-p:EnableCompressionInSingleFile=true","-p:DebugType=none","-p:ContinuousIntegrationBuild=true","-p:Deterministic=true","-p:PathMap="+str(project)+"=/_/ps5","--nologo"]
        result=subprocess.run(args,cwd=project,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,env=safe_env,timeout=240)
        err=re.findall(rb"error ((?:CS|NU|MSB|NETSDK)[0-9]+)",result.stdout);warn=re.findall(rb"warning ((?:CS|NU|MSB|NETSDK)[0-9]+)",result.stdout)
        print("HISTORICAL_PUBLISH_EXIT="+str(result.returncode)+" ERRORS="+str(len(err))+" WARNINGS="+str(len(warn))+" CODES="+",".join(sorted(set(x.decode() for x in err))),flush=True)
        if result.returncode:fail("HISTORICAL_PUBLISH_FAILED")
        if {p.relative_to(project).as_posix():sha(p.read_bytes()) for p in source.rglob("*.cs")}!=current:fail("SOURCE_CHANGED_DURING_PUBLISH")
        exe=(publish/"PS5-Windows-Hub.exe").read_bytes()
        dll=(project/"bin"/"Release"/"net8.0-windows7.0"/"win-x64"/"PS5-Windows-Hub.dll").read_bytes()
        inner,entries=embedded(exe)
        if inner!=dll:fail("BUNDLED_DLL_SIDECAR_MISMATCH")
        stage=work/"package-stage";stage.mkdir()
        members={"PS5-Windows-Hub.exe":exe,"PS5-Windows-Hub.dll":dll}
        for name,data in members.items():(stage/name).write_bytes(data)
        package=work/"PS5-Windows-Hub-0.1.7.zip"
        with zipfile.ZipFile(package,"x",compression=zipfile.ZIP_DEFLATED,compresslevel=9) as z:
            for name,data in members.items():
                entry=zipfile.ZipInfo(name,(2026,12,14,0,0,0));entry.create_system=3;entry.external_attr=(stat.S_IFREG|0o644)<<16
                z.writestr(entry,data,compress_type=zipfile.ZIP_DEFLATED,compresslevel=9)
        if not 0<package.stat().st_size<=100*1024**2:fail("QA_PACKAGE_SIZE_LIMIT")
        with zipfile.ZipFile(package) as z:
            if z.namelist()!=list(members) or z.testzip() or any(z.read(n)!=b for n,b in members.items()):fail("PACKAGE_READBACK_MISMATCH")
        receipt={"source_delta":"30 unchanged original files, exact MainForm 73 diagnostics bytes and 80 experimental navigation visibility bytes, version attributes only, 4 benign files","package_version":"0.1.7","package_bytes":package.stat().st_size,"package_sha256":sha(package.read_bytes()),"members":[{"name":n,"size":len(b),"sha256":sha(b)} for n,b in members.items()],"embedded_dll_exact":True,"bundle_entries":entries,"original_production_keys_accessed":False,"publication_allowed":False,"signed_original_update":False}
        (work/"package-receipt.json").write_text(json.dumps(receipt),encoding="utf-8")
        print("ACTUAL_ORIGINAL_SOURCE_PACKAGE_TWO_MEMBERS_BUNDLE_SIDECAR_EXACT "+json.dumps(receipt,separators=(",",":")),flush=True)
        # Separate managed QA harness uses original verifier API only; no app/runtime changes.
        refs=[]
        for l in rsp.decode("utf-8-sig").splitlines():
            if l.startswith("-r:"):
                p=l[3:].strip('"').replace("/","\\").split("\\")
                if p[-4]!="shared" or p[-3] not in ("Microsoft.NETCore.App","Microsoft.WindowsDesktop.App") or p[-2]!="8.0.34":fail("HARNESS_REFERENCE_SCOPE")
                q=root/"shared"/p[-3]/"8.0.34"/p[-1]
                if not q.is_file():fail("HARNESS_REFERENCE_MISSING")
                refs.append(q)
        if len(refs)!=219:fail("HARNESS_REFERENCE_COUNT")
        harness=work/"trust-harness";harness.mkdir()
        target=harness/"PackageTrustQa.dll"
        args=[str(dotnet),str(csc),"-nologo","-target:exe","-langversion:preview","-nostdlib+","-deterministic+","-out:"+str(target)]+["-r:"+str(p) for p in refs]+[str(HERE/"PackageTrustQa.cs")]
        result=subprocess.run(args,cwd=work,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,env=safe_env,timeout=90)
        err=re.findall(rb"error (CS[0-9]+)",result.stdout)
        print("PACKAGE_TRUST_HARNESS_COMPILER_EXIT="+str(result.returncode)+" ERRORS="+str(len(err))+" CODES="+",".join(sorted(set(x.decode() for x in err))),flush=True)
        if result.returncode or not target.is_file():fail("TRUST_HARNESS_COMPILE_FAILED")
        cfg={"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.WindowsDesktop.App","version":"8.0.34"},"rollForward":"Disable"}}
        (harness/"PackageTrustQa.runtimeconfig.json").write_text(json.dumps(cfg),encoding="utf-8")
    finally:
        # Private source removed before external UI/trust tests. Always-step removes entire run-owned tree.
        if source.exists():scope.remove_owned_tree(source,project,"Source")
if __name__=="__main__":
    try:main()
    except Exception as e:
        print("FAIL_CLOSED "+(str(e) if isinstance(e,RuntimeError) and re.fullmatch(r"[A-Z0-9_]+",str(e)) else type(e).__name__),flush=True)
        sys.exit(1)
