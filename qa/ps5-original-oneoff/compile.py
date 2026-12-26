import base64,collections,hashlib,io,json,ntpath,os,pathlib,re,shutil,stat,subprocess,sys,zipfile

# Only the encrypted environment secret step invokes this script. Never emit source/compiler messages.
SECRET_NAMES=["PS5_QA_20261226_016_SRC_"+x for x in "ABCD"]
NEST_SHA="d6edea3c416ac26fc8afebdd415a146050998153de053758d2d28fc4d3fe1f30"
RSP_SHA="8b14b93a815dbba8215fa9d74a25607faf7c749fdafe208649f76c71cd5243e3"
MAIN_SHA="cda91fff04403254640505e84390e637bbb305ef95e4207fef37bab64e5f15ec"
CANDIDATE_SHA="3a679db7230bcc79b15c5e6a1cf82f8bf43ae989aa34ff5b56c9d7f79a2e0bc4"
ANCHOR_HASH="68d37b52e511b48bb0ec2d36d28e563cd1eaa117626bf3627f5d357654488212"
NEW_CALL=b"OriginalSettingsDiagnosticsBridge.AddTo(flowLayoutPanel, this);"
ORIGINAL_DLL_SHA="31d5c08ade1fee27937cb73a80e9a3a2bdb0f4c74ecac289aa0a63aab41fced1"
FLAGS=["-nologo","-target:winexe","-langversion:preview","-nullable:annotations","-unsafe","-nostdlib+","-deterministic+"]
def sha(b):return hashlib.sha256(b).hexdigest()
def fail(code):raise RuntimeError(code)
def digest(p):return sha(p.read_bytes())
def physical_dir(p):
    p=pathlib.Path(p)
    if not p.is_absolute() or p.resolve(strict=True)!=p:fail("RUNNER_PHYSICAL_PATH_REQUIRED")
    for d in (p,*p.parents):
        st=d.lstat()
        if not stat.S_ISDIR(st.st_mode) or getattr(st,"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT:
            fail("RUNNER_REPARSE_ANCESTOR_REJECTED")
    return p
def remove_owned_tree(target,parent,leaf):
    parent=physical_dir(parent)
    target=pathlib.Path(target)
    if target!=parent/leaf or target.name!=leaf or not target.is_absolute():
        fail("RUNNER_CLEANUP_TARGET_MISMATCH")
    if not target.exists():return
    physical_dir(target)
    # Inspect without following links; fail closed on any linked child.
    stack=[target]
    while stack:
        d=stack.pop()
        for child in d.iterdir():
            st=child.lstat()
            if stat.S_ISLNK(st.st_mode) or getattr(st,"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT:
                fail("RUNNER_CLEANUP_REPARSE_REJECTED")
            if stat.S_ISDIR(st.st_mode):stack.append(child)
    shutil.rmtree(target)

def main():
    if os.environ.get("GITHUB_ACTIONS")!="true" or os.environ.get("GITHUB_REPOSITORY")!="loudply0-eng/PS5-Windows-Hub-Builder" or os.environ.get("GITHUB_REF")!="refs/heads/main":
        fail("RUNNER_SCOPE_REFUSED")
    chunks=[os.environ.pop(n,"") for n in SECRET_NAMES]
    if any(len(x)!=27891 for x in chunks):fail("SOURCE_CHUNK_LENGTH_MISMATCH")
    raw=base64.b64decode("".join(chunks),validate=True)
    del chunks
    if len(raw)!=83671 or sha(raw)!=NEST_SHA:fail("SOURCE_ARCHIVE_PIN_MISMATCH")
    runner_temp=physical_dir(pathlib.Path(os.environ["RUNNER_TEMP"]))
    work=runner_temp/"ps5-original-source-oneoff-20261226"
    if work.exists():fail("RUNNER_WORK_ROOT_ALREADY_EXISTS")
    work.mkdir()
    (work/"qa-owned-marker.json").write_text(json.dumps({"run_id":os.environ["GITHUB_RUN_ID"],"run_attempt":os.environ["GITHUB_RUN_ATTEMPT"]}),encoding="utf-8")
    source=work/"source";source.mkdir()
    compiled=False
    try:
        with zipfile.ZipFile(io.BytesIO(raw)) as z:
            infos=z.infolist();names=[i.filename for i in infos]
            if len(names)!=34 or len(set(names))!=34 or sum(n.endswith(".cs") for n in names)!=32 or set(n for n in names if not n.endswith(".cs"))!={"Build-015.rsp","Build-016.rsp"}:
                fail("SOURCE_INVENTORY_MISMATCH")
            rsp=z.read("Build-016.rsp")
            if len(rsp)!=24727 or sha(rsp)!=RSP_SHA:fail("RESPONSE_PIN_MISMATCH")
            mapped={}
            for info in infos:
                if not info.filename.endswith(".cs"):continue
                if not info.filename.startswith("Source/") or any(p in ("",".","..") for p in info.filename.split("/")) or ":" in info.filename or "\\" in info.filename or info.file_size>200000 or (info.external_attr>>16)&0xf000 not in (0,0x8000):
                    fail("SOURCE_MEMBER_PATH_REJECTED")
                name=pathlib.PurePosixPath(info.filename).name
                if name.lower() in mapped:fail("SOURCE_BASENAME_DUPLICATE")
                dest=source/name
                dest.write_bytes(z.read(info))
                mapped[name.lower()]=dest
        del raw
        lines=rsp.decode("utf-8-sig").splitlines()
        if len(lines)!=259 or lines[:7]!=FLAGS:fail("RESPONSE_FLAGS_MISMATCH")
        dotnet_root=pathlib.Path(os.environ.get("DOTNET_ROOT",r"C:\Program Files\dotnet"))
        dotnet=dotnet_root/"dotnet.exe";csc=dotnet_root/"sdk"/"8.0.428"/"Roslyn"/"bincore"/"csc.dll"
        if not dotnet.is_file() or not csc.is_file():fail("PINNED_SDK_NOT_INSTALLED")
        ref_paths=[];src_paths=[];counts=collections.Counter();outs=0
        for line in lines[7:]:
            if line.startswith("-out:"):outs+=1;continue
            if line.startswith("-r:"):
                old=line[3:].strip('"');parts=old.replace("/","\\").split("\\")
                if len(parts)<4 or parts[-4]!="shared" or parts[-3] not in ("Microsoft.NETCore.App","Microsoft.WindowsDesktop.App") or parts[-2]!="8.0.34":fail("REFERENCE_FAMILY_MISMATCH")
                ref=dotnet_root/"shared"/parts[-3]/"8.0.34"/parts[-1]
                if not ref.is_file():fail("PINNED_RUNTIME_REFERENCE_MISSING")
                counts[parts[-3]]+=1;ref_paths.append(ref)
            elif line.rstrip('"').lower().endswith(".cs"):
                name=ntpath.basename(line.strip('"')).lower()
                if name not in mapped:fail("RESPONSE_SOURCE_INPUT_MISSING")
                src_paths.append(mapped[name])
            else:fail("UNEXPECTED_RESPONSE_FLAG")
        if outs!=1 or len(ref_paths)!=219 or len(set(x.name.lower() for x in ref_paths))!=219 or counts!={"Microsoft.NETCore.App":168,"Microsoft.WindowsDesktop.App":51} or len(src_paths)!=32 or len(set(src_paths))!=32:
            fail("RESPONSE_INVENTORY_MISMATCH")
        if digest(mapped["mainform.cs"])!=MAIN_SHA:fail("MAINFORM_PIN_MISMATCH")
        base=work/"baseline";base.mkdir()
        candidate=work/"candidate";candidate.mkdir()
        harness=work/"harness";harness.mkdir()
        def compile_to(target,inputs,kind):
            # Paths and diagnostics are private; emit only compiler codes/counts, never text or source.
            args=[str(dotnet),str(csc)]+FLAGS+["-out:"+str(target)]+["-r:"+str(p) for p in ref_paths]+[str(p) for p in inputs]
            result=subprocess.run(args,cwd=work,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,env={k:v for k,v in os.environ.items() if k not in SECRET_NAMES},timeout=120)
            errors=re.findall(rb"error (CS[0-9]+)",result.stdout)
            warnings=re.findall(rb"warning (CS[0-9]+)",result.stdout)
            print(kind+"_COMPILER_EXIT="+str(result.returncode)+" ERRORS="+str(len(errors))+" WARNINGS="+str(len(warnings))+" CODES="+",".join(sorted(set(x.decode() for x in errors))),flush=True)
            if result.returncode or not target.is_file():fail(kind+"_COMPILE_FAILED")
        base_dll=base/"PS5-Windows-Hub.dll"
        compile_to(base_dll,src_paths,"BASELINE")
        baseline_sha=digest(base_dll)
        print("BASELINE_SOURCE32_REFS219_SDK8_0_428_RUNTIME8_0_34_COMPILED SHA256="+baseline_sha+" SIGNED016_DLL_EXACT="+str(baseline_sha==ORIGINAL_DLL_SHA),flush=True)
        # One ordinary Settings anchor, identified by hash rather than public private-source text.
        main_data=mapped["mainform.cs"].read_bytes()
        if len(main_data)!=135666 or sha(main_data)!=MAIN_SHA:fail("MAINFORM_PIN_MISMATCH")
        matches=[l for l in main_data.splitlines(keepends=True) if sha(l.strip())==ANCHOR_HASH]
        if len(matches)!=1:fail("SETTINGS_ANCHOR_COUNT_MISMATCH")
        orig=matches[0]
        newline=b"\r\n" if orig.endswith(b"\r\n") else b"\n"
        indent=orig[:len(orig)-len(orig.lstrip(b" \t"))]
        if not orig.endswith(newline):fail("ANCHOR_NEWLINE_MISMATCH")
        patched=main_data.replace(orig,orig+indent+NEW_CALL+newline,1)
        if len(patched)!=135739 or sha(patched)!=CANDIDATE_SHA or patched.replace(indent+NEW_CALL+newline,b"",1)!=main_data:
            fail("TARGETED_TRANSFORM_MISMATCH")
        # Save only in disposable scratch source after baseline succeeded; never touch owner archive.
        mapped["mainform.cs"].write_bytes(patched)
        adapter=pathlib.Path(__file__).resolve().parent/"adapter"
        files=sorted(adapter.glob("*.cs"))
        if len(files)!=4:fail("ADAPTER_INPUT_COUNT")
        candidate_dll=candidate/"PS5-Windows-Hub.dll"
        compile_to(candidate_dll,src_paths+files,"CANDIDATE")
        hsrc=pathlib.Path(__file__).resolve().parent/"OriginalPortUiQa.cs"
        htarget=harness/"OriginalPortUiQa.dll"
        compile_to(htarget,[hsrc],"HARNESS")
        cfg={"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.WindowsDesktop.App","version":"8.0.34"},"rollForward":"Disable"}}
        (harness/"OriginalPortUiQa.runtimeconfig.json").write_text(json.dumps(cfg),encoding="utf-8")
        print("MAINFORM_ONLY_73_BYTES_ADDED_AND_4_BENIGN_FILES_COMPILED CANDIDATE_DLL_SHA256="+digest(candidate_dll),flush=True)
        compiled=True
    finally:
        # Source files, response archive and plaintext are never artifacts, and do not survive into the UI step.
        if source.exists():remove_owned_tree(source,work,'source')
        if not compiled and work.exists():remove_owned_tree(work,runner_temp,'ps5-original-source-oneoff-20261226')
if __name__=="__main__":
    try:main()
    except Exception as e:
        # Only known constant failure codes; unexpected exception details may contain private source paths.
        print("FAIL_CLOSED "+(str(e) if isinstance(e,RuntimeError) and re.fullmatch(r"[A-Z0-9_]+",str(e)) else type(e).__name__),flush=True)
        sys.exit(1)
