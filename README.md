# PS5 Windows Hub — Builder

Public, owner-triggered Windows CI for PS5 Windows Hub.

## Current workflow

`.github/workflows/build-windows.yml` builds a pinned AnyPS5 relinker-only preview and two read-only package components:

- AnyPS5 v0.1.5 relinker-only target, pinned to commit `62bd7dd61e2b8a7a59262c4c145edff549bae5b9`
- `ABRJPackageProvider.dll`: C ABI over the source-backed FIH/NAPS/CNT package reader, exposing app0 stat/list/read-at operations without extracting the game tree
- `ABRJKrakenDecoder.dll`: a NativeAOT shared decoder for supported Kraken block modes

The package provider opens the original PKG/FPKG read-only. Its file API uses UTF-8 relative paths and opaque 64-bit IDs; reads are range-based against the original package. The Kraken plugin is loaded beside the host executable by the provider DLL when present.

## Current limitation

This workflow does **not yet build the complete AnyPS5 game runtime or connect its app0 archive hooks to the new provider**. AnyPS5 stdio/mmap access and the full runtime hand-off remain integration tasks. The preview is not a playable-engine release and has not booted a PS5 game.

The parser currently accepts structurally valid, readable debug FIH/NAPS packages with unencrypted CNT metadata and supported raw/stored or Kraken blocks. Retail/encrypted PFS, SELF decryption and unsupported Kraken entropy modes are rejected. Package mounting alone is not proof of game compatibility.

## Build scope

- Trigger: manual `workflow_dispatch` and pull requests targeting `main`
- Runner: GitHub-hosted Windows runner
- Toolchain: MSYS2 UCRT64 / MinGW-w64 and .NET 10 NativeAOT
- Tests: AnyPS5 relinker CTest label; package provider compile and NativeAOT publish
- Output: relinker executable, package-provider DLL, Kraken decoder DLL, upstream source, Builder source and license notices
- Artifact retention: 14 days

Only the GitHub account `loudply0-eng` can start the manual workflow. It uses no secrets or private-repository token.

## Upstream and licenses

- AnyPS5: https://github.com/boykopovar/AnyPS5 (GPL-2.0-only)
- Kraken decoder: https://github.com/pearlxcore/ProsperoPkgTool (MIT)

Any distributed derivative incorporating AnyPS5 must meet GPL-2.0-only source and notice requirements. The workflow includes corresponding source archives and applicable license notices with its artifact.

## Security

- No private Core checkout.
- No secrets, signing keys, game files, firmware or console keys.
- Third-party actions are pinned to full commit SHAs.
- Package files are opened read-only; no DRM circumvention or key extraction is implemented.
