#!/usr/bin/env python3
"""Offline qualification for a future original PS5 Windows release. No network,
credentials, signing, deployment or installation. Caller MUST independently
authenticate GitHub API responses, intent and current stable pointer.
Not wired to any workflow. Do not feed request-supplied "API" JSON to this gate.
"""
import base64
import hashlib
import json
import pathlib
import re
import stat
import subprocess
import tempfile
import zipfile

BUILDER = "loudply0-eng/PS5-Windows-Hub-Builder"
BUILDER_ID = 1469726932
CORE = "loudply0-eng/PS5-Windows-Hub-Core"
CORE_ID = 1469726472
OWNER_ID = 277810005
BASE = "https://updates.mahmoudaljuorany.store/ps5-windows/stable/"
KEY = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEijzMLeIFygR8rMMlITN1rfCHTncbjih/+N4uWikQG4y2v+XPS8iuh5w+STGLKG0zBw8oiZw2GwH7cyh/sdRajg=="
KEY_SHA = "773d9d46e3f8904cacdf4b4bcf0ac415db529c2dc11d1b827cc3ca1edb2bca6d"
MEMBERS = {"PS5-Windows-Hub.exe", "PS5-Windows-Hub.dll"}
MAX_PACKAGE = 100 * 1024**2
MAX_MEMBER = 200 * 1024**2


def need(ok, code):
    if not ok:
        raise ValueError(code)


def unique(pairs):
    out = {}
    for k, v in pairs:
        need(k not in out, "DUPLICATE_JSON_FIELD")
        out[k] = v
    return out


def parse(raw, cap):
    need(type(raw) is bytes and 0 < len(raw) <= cap, "JSON_SIZE")
    d = json.loads(raw.decode("utf-8"), object_pairs_hook=unique,
                   parse_constant=lambda _: (_ for _ in ()).throw(ValueError("JSON_CONSTANT")))
    need(type(d) is dict, "JSON_OBJECT")
    return d


def shape(d, fields):
    need(type(d) is dict and set(d) == set(fields.split()), "JSON_SCHEMA")


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def hexpin(x, n=64):
    return type(x) is str and re.fullmatch(r"[a-f0-9]{%d}" % n, x) is not None


def version(v):
    need(type(v) is str and re.fullmatch(r"(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})", v), "VERSION_FORMAT")
    return tuple(map(int, v.split(".")))


def pinned_int(x):
    return type(x) is int and x > 0


def file_pin(p, cap):
    p = pathlib.Path(p)
    s = p.lstat()
    need(stat.S_ISREG(s.st_mode) and not p.is_symlink() and 0 < s.st_size <= cap, "FILE_SCOPE")
    h = hashlib.sha256()
    n = 0
    with p.open("rb") as f:
        for b in iter(lambda: f.read(1024 * 1024), b""):
            n += len(b)
            need(n <= cap, "FILE_LIMIT")
            h.update(b)
    need(n == s.st_size, "FILE_CHANGED")
    return n, h.hexdigest()


def manifest(raw):
    m = parse(raw, 8192)
    shape(m, "version minimum_supported_version asset_name asset_url size_bytes sha256 release_notes")
    v = version(m["version"])
    need(version(m["minimum_supported_version"]) < v, "MINIMUM_VERSION")
    name = "PS5-Windows-Hub-" + m["version"] + ".zip"
    need(m["asset_name"] == name and m["asset_url"] == BASE + "releases/v" + m["version"] + "/" + name, "ORIGINAL_CHANNEL")
    need(type(m["size_bytes"]) is int and 0 < m["size_bytes"] <= MAX_PACKAGE and hexpin(m["sha256"]), "PACKAGE_PIN")
    need(type(m["release_notes"]) is str and 0 < len(m["release_notes"]) <= 2048 and not any(ord(c) < 32 and c not in "\r\n\t" for c in m["release_notes"]), "RELEASE_NOTES")
    return m


def original_signature(raw, sig64):
    need(type(sig64) is bytes and 8 <= len(sig64) <= 128, "SIGNATURE_SIZE")
    key = base64.b64decode(KEY, validate=True)
    need(sha(key) == KEY_SHA, "ORIGINAL_KEY_PIN")
    sig = base64.b64decode(sig64.strip(), validate=True)
    need(8 <= len(sig) <= 80, "SIGNATURE_DER_SIZE")
    with tempfile.TemporaryDirectory(prefix="ps5-verify-") as root:
        p = pathlib.Path(root)
        for name, body in (("public.der", key), ("manifest.json", raw), ("signature.der", sig)):
            (p/name).write_bytes(body)
        for cmd in (["openssl","pkey","-pubin","-inform","DER","-in","public.der","-out","public.pem"],
                    ["openssl","dgst","-sha256","-verify","public.pem","-signature","signature.der","manifest.json"]):
            result = subprocess.run(cmd, cwd=root, stdin=subprocess.DEVNULL,
                                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=15)
            need(result.returncode == 0, "ORIGINAL_SIGNATURE_REFUSED")
    return manifest(raw)


def qualify_intent(intent_raw, old_raw, old_sig):
    i = parse(intent_raw, 8192)
    shape(i, "schema builder_commit core_commit core_tree source_archive_sha256 version previous_manifest_sha256 previous_version release_notes workflow_id")
    need(i["schema"] == "ps5-original-release-intent-v1", "INTENT_SCHEMA")
    for f in ("builder_commit", "core_commit", "core_tree"):
        need(hexpin(i[f], 40), "COMMIT_PIN")
    for f in ("source_archive_sha256", "previous_manifest_sha256"):
        need(hexpin(i[f]), "SOURCE_OR_PREDECESSOR_PIN")
    for f in ("workflow_id",):
        need(pinned_int(i[f]), "GITHUB_ID_PIN")
    old = original_signature(old_raw, old_sig)
    need(sha(old_raw) == i["previous_manifest_sha256"] and old["version"] == i["previous_version"], "CURRENT_POINTER_CHANGED")
    need(version(i["version"]) > version(old["version"]), "STABLE_NOT_MONOTONIC")
    return i, old


def verify_github(i, run, artifact, builder_branch, core_branch, core_repo):
    """Call only with fresh, separately authenticated GETs from GitHub REST.
    The future receiver is responsible for selecting the one exact run and unique
    artifact for the intent, preventing redirects/response substitution
    and proving the approved-intent provenance; any one missing field is refusal.
    """
    need(core_repo.get("id") == CORE_ID and core_repo.get("full_name") == CORE
         and core_repo.get("private") is True and core_repo.get("owner", {}).get("id") == OWNER_ID, "PRIVATE_CORE_IDENTITY")
    for b, pin in ((builder_branch, i["builder_commit"]), (core_branch, i["core_commit"])):
        need(b.get("name") == "main" and b.get("protected") is True
             and b.get("commit", {}).get("sha") == pin, "REVIEWED_HEAD_NOT_PROTECTED_OR_MOVED")
    core_tree = core_branch.get("commit", {}).get("commit", {}).get("tree", {}).get("sha")
    need(core_tree == i["core_tree"], "CORE_TREE_PIN")
    repo = run.get("repository", {})
    head = run.get("head_repository", {})
    for r in (repo, head):
        need(r.get("id") == BUILDER_ID and r.get("full_name") == BUILDER
             and r.get("owner", {}).get("id") == OWNER_ID, "BUILDER_IDENTITY")
    need(pinned_int(run.get("id")) and run.get("workflow_id") == i["workflow_id"]
         and run.get("head_branch") == "main" and run.get("head_sha") == i["builder_commit"]
         and run.get("event") == "workflow_dispatch" and run.get("run_attempt") == 1
         and run.get("status") == "completed" and run.get("conclusion") == "success"
         and run.get("actor", {}).get("id") == OWNER_ID
         and run.get("triggering_actor", {}).get("id") == OWNER_ID, "QUALIFIED_RUN_REQUIRED")
    arun = artifact.get("workflow_run") or {}
    need(arun.get("id") == run["id"] and arun.get("head_sha") == i["builder_commit"]
         and arun.get("repository_id") == BUILDER_ID and arun.get("head_repository_id") == BUILDER_ID, "ARTIFACT_PROVENANCE")
    need(pinned_int(artifact.get("id")) and artifact.get("expired") is False
         and artifact.get("name") == "ps5-original-qualified-" + i["version"] + "-" + str(run["id"])
         and pinned_int(artifact.get("size_in_bytes"))
         and re.fullmatch(r"sha256:[a-f0-9]{64}", artifact.get("digest") or ""), "ENCRYPTED_ARTIFACT_IDENTITY")


def verify_cipher_artifact(path, artifact, ciphertext):
    need(file_pin(path, MAX_PACKAGE + 1024**2) ==
         (artifact["size_in_bytes"], artifact["digest"][7:]), "AUTHENTICATED_ARTIFACT_PIN")
    with zipfile.ZipFile(path) as z:
        entries = z.infolist()
        need(len(entries) == 1 and entries[0].filename == "candidate.cms", "CIPHERTEXT_ONLY_ARTIFACT")
        e = entries[0]
        need(not e.is_dir() and not e.flag_bits & 1 and 0 < e.file_size <= MAX_PACKAGE + 1024**2
             and (e.external_attr >> 16) & 0xF000 in (0, stat.S_IFREG), "CIPHERTEXT_ENTRY")
        h = hashlib.sha256()
        n = 0
        with z.open(e) as f:
            for b in iter(lambda: f.read(1024**2), b""):
                n += len(b)
                need(n <= e.file_size, "CIPHERTEXT_BOUND")
                h.update(b)
        need((n,h.hexdigest()) == file_pin(ciphertext, MAX_PACKAGE + 1024**2), "EXACT_CIPHERTEXT_MISMATCH")


def validate_members(package, pins):
    need(type(pins) is dict and set(pins) == MEMBERS, "PACKAGE_MEMBER_PINS")
    with zipfile.ZipFile(package) as z:
        entries = z.infolist()
        need(len(entries) == 2 and {f.filename for f in entries} == MEMBERS, "EXACT_LAUNCHER_MEMBERS")
        for e in entries:
            pin = pins[e.filename]
            shape(pin, "size sha256")
            need(type(pin["size"]) is int and 0 < e.file_size == pin["size"] <= MAX_MEMBER
                 and hexpin(pin["sha256"]) and not e.flag_bits & 1 and not e.is_dir()
                 and (e.external_attr >> 16) & 0xF000 in (0, stat.S_IFREG), "MEMBER_SCOPE")
            h = hashlib.sha256()
            n = 0
            with z.open(e) as f:
                for b in iter(lambda: f.read(1024**2), b""):
                    n += len(b)
                    need(n <= e.file_size, "MEMBER_BOUND")
                    h.update(b)
            need(n == pin["size"] and h.hexdigest() == pin["sha256"], "EXACT_MEMBER_DIGEST")


def qualify_package(intent_raw, old_raw, old_sig, run, artifact, builder_branch,
                    core_branch, core_repo, outer_zip, ciphertext, receipt_raw, package):
    """Only call after authenticated CMS decrypt and extraction into private scratch.
    Build receipt is inside that exact envelope; caller MUST bind receipt/package
    to decrypted exact ciphertext, never accept independent external file paths.
    Returns exact original-updater shaped bytes, not a signature or authorization.
    """
    i, old = qualify_intent(intent_raw, old_raw, old_sig)
    verify_github(i, run, artifact, builder_branch, core_branch, core_repo)
    verify_cipher_artifact(outer_zip, artifact, ciphertext)
    r = parse(receipt_raw, 8192)
    shape(r, "schema intent_sha256 builder_commit core_commit core_tree source_archive_sha256 version run_id run_attempt package_bytes package_sha256 members embedded_dll_exact isolated_app_acceptance")
    expect = {"schema": "ps5-original-qualified-build-v1", "intent_sha256": sha(intent_raw),
              "run_attempt": 1, "embedded_dll_exact": True, "isolated_app_acceptance": True}
    for k in ("builder_commit","core_commit","core_tree","source_archive_sha256","version"):
        expect[k] = i[k]
    expect["run_id"] = run["id"]
    need(all(type(r[k]) is type(v) and r[k] == v for k,v in expect.items()), "BUILD_RECEIPT_PIN")
    need(type(r["package_bytes"]) is int and hexpin(r["package_sha256"]) and file_pin(package, MAX_PACKAGE) == (r["package_bytes"],r["package_sha256"]), "CANDIDATE_PACKAGE_PIN")
    validate_members(package, r["members"])
    name = "PS5-Windows-Hub-" + i["version"] + ".zip"
    m = {"version": i["version"], "minimum_supported_version": old["version"],
         "asset_name": name, "asset_url": BASE + "releases/v" + i["version"] + "/" + name,
         "size_bytes": r["package_bytes"], "sha256": r["package_sha256"], "release_notes": i["release_notes"]}
    raw = json.dumps(m, ensure_ascii=False, separators=(",",":")).encode("utf-8")
    manifest(raw)
    return raw


def verify_signed_candidate(expected_raw, returned_raw, returned_sig):
    need(expected_raw == returned_raw, "SIGNER_CHANGED_MANIFEST")
    return original_signature(returned_raw, returned_sig)
