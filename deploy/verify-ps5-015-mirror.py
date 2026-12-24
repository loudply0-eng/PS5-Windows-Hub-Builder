#!/usr/bin/env python3
"""Verify the already public original Oracle 0.1.5 launcher update; never build or sign."""
import base64, hashlib, json, pathlib, re, subprocess, sys, urllib.request, zipfile

BASE = "https://updates.mahmoudaljuorany.store/ps5-windows/stable/"
TAG = "ps5-windows-hub-0.1.5-oracle-mirror"
APK = "PS5-Windows-Hub-0.1.5.zip"
PINS = {
    "manifest.json": (500, "378d75ec5dac1c9cc39e6e95db70026d691768bc73f8a5caf6b4607ab4c040ce"),
    "manifest.sig.base64": (97, "7a44940ff515917d7dc005bf0a213bffc70b44beac1d3f9154d285fe5fc50930"),
    APK: (85097695, "9ff0c0d4d2476d49b335ce777990079f8454295af66c40e32f1532b4283b5288"),
}
MEMBERS = {
    "PS5-Windows-Hub.exe": (162698240, "ebde00178017f175d3403975ddcc56a6045510f6ac0237e64c149f7be4cfb417"),
    "PS5-Windows-Hub.dll": (252416, "648c73e498f4324f63e290e73fc064781e222d2416f6aaec8e37ba31ed98bbd8"),
}
KEY = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEijzMLeIFygR8rMMlITN1rfCHTncbjih/+N4uWikQG4y2v+XPS8iuh5w+STGLKG0zBw8oiZw2GwH7cyh/sdRajg=="
KEY_SHA = "773d9d46e3f8904cacdf4b4bcf0ac415db529c2dc11d1b827cc3ca1edb2bca6d"

def need(condition, reason):
    if not condition:
        raise ValueError(reason)

class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ValueError("unexpected redirect")

def fetch(url, dst, pin):
    opener = urllib.request.build_opener(NoRedirect())
    need(url.startswith(BASE), "unexpected origin")
    total = 0
    h = hashlib.sha256()
    with opener.open(urllib.request.Request(url, headers={"User-Agent":"PS5Hub-Mirror-Verify/1"}), timeout=30) as r:
        need(r.status == 200 and r.geturl() == url, "unexpected HTTP response")
        with dst.open("xb") as f:
            for chunk in iter(lambda: r.read(1024*1024), b""):
                total += len(chunk)
                need(total <= pin[0], "oversized release asset")
                h.update(chunk)
                f.write(chunk)
    need((total,h.hexdigest()) == pin, "release pin mismatch: "+dst.name)

def check_file(p, pin):
    need(not p.is_symlink() and p.is_file() and p.stat().st_size == pin[0], "invalid asset: "+p.name)
    with p.open("rb") as f:
        need(hashlib.file_digest(f, "sha256").hexdigest() == pin[1], "wrong asset digest: "+p.name)

def unique_pairs(pairs):
    d = {}
    for k,v in pairs:
        need(k not in d, "duplicate manifest field")
        d[k]=v
    return d

def verify_metadata(d, scratch):
    for name in ("manifest.json","manifest.sig.base64"):
        check_file(d/name,PINS[name])
    key = base64.b64decode(KEY, validate=True)
    need(hashlib.sha256(key).hexdigest()==KEY_SHA, "public key mismatch")
    sig = base64.b64decode((d/"manifest.sig.base64").read_bytes().strip(), validate=True)
    need(8<=len(sig)<=80, "invalid signature size")
    scratch.mkdir()
    (scratch/"public.der").write_bytes(key)
    (scratch/"signature.der").write_bytes(sig)
    subprocess.run(["openssl", "pkey", "-pubin", "-inform", "DER", "-in", str(scratch/"public.der"), "-out", str(scratch/"public.pem")], check=True)
    subprocess.run(["openssl","dgst","-sha256","-verify",str(scratch/"public.pem"),"-signature",str(scratch/"signature.der"),str(d/"manifest.json")],check=True)
    m=json.loads((d/"manifest.json").read_bytes(), object_pairs_hook=unique_pairs)
    need(set(m)=={"version","minimum_supported_version","asset_name","asset_url","size_bytes","sha256","release_notes"}, "wrong fields")
    need(m["version"]=="0.1.5" and m["minimum_supported_version"]=="0.1.4", "wrong version")
    need(m["asset_name"]==APK and m["asset_url"]==BASE+"releases/v0.1.5/"+APK, "wrong asset URL")
    need((m["size_bytes"],m["sha256"])==PINS[APK] and isinstance(m["release_notes"],str), "wrong release identity")
    return m

def verify_package(d):
    check_file(d/APK, PINS[APK])
    with zipfile.ZipFile(d/APK) as z:
        entries=z.infolist()
        need(len(entries)==2 and {f.filename for f in entries}==set(MEMBERS), "not the original two-member launcher archive")
        for f in entries:
            pin=MEMBERS[f.filename]
            need(f.file_size==pin[0] and not f.is_dir() and not (f.flag_bits&1), "wrong member size/type")
            h=hashlib.sha256()
            total=0
            with z.open(f) as stream:
                for chunk in iter(lambda: stream.read(1024*1024), b""):
                    total+=len(chunk)
                    need(total<=pin[0],"oversized launcher member")
                    h.update(chunk)
            need((total,h.hexdigest())==pin,"wrong installed launcher member")
    print("ORIGINAL_SIGNED_015_PACKAGE_AND_BOTH_LAUNCHER_MEMBERS_EXACT")

def main():
    need(len(sys.argv)==4 and sys.argv[1] in ("fetch","verify"), "usage: verify-ps5-015-mirror.py fetch|verify ASSET_DIR SCRATCH")
    mode,d,scratch=sys.argv[1],pathlib.Path(sys.argv[2]),pathlib.Path(sys.argv[3])
    if mode=="fetch":
        d.mkdir()
        for n in ("manifest.json","manifest.sig.base64"):
            fetch(BASE+n,d/n,PINS[n])
    m=verify_metadata(d,scratch)
    if mode=="fetch":
        fetch(m["asset_url"],d/APK,PINS[APK])
    need({p.name for p in d.iterdir()}==set(PINS),"unexpected extra assets")
    verify_package(d)

if __name__=="__main__":
    main()
