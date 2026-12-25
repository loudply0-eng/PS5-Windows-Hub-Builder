# PS5 Windows Hub — Builder

Public, owner-triggered Windows CI for the PS5 Windows Hub engine work.

## Current implementation

The Windows workflow pins AnyPS5 v0.1.5 at commit `62bd7dd61e2b8a7a59262c4c145edff549bae5b9`, applies a small overlay, and builds the engine with two source-backed package components:

- `ABRJPackageProvider.dll`: stable C ABI over the read-only FIH/NAPS/CNT reader. It exposes app0 stat, directory listing and positional range reads against the original `.pkg/.fpkg`.
- `ABRJKrakenDecoder.dll`: a separate .NET 10 NativeAOT plugin for the supported Kraken block modes.

The AnyPS5 overlay reads `ABRJ_APP0_PKG` on Windows, loads the provider DLL beside the executable, and uses the app0 provider for archive lookups and range reads. The file-descriptor path is connected to read-only stdio operations; Windows private mappings use the existing `pread` route to populate only the requested mapped range.

The game tree is not extracted into a duplicate folder. The provider keeps the source package open read-only and retains bounded metadata/block caches.

## Current verification boundary

The overlay and workflow are in a draft PR and **have not yet passed a full Windows build or test run**. A real PS5 game has not been booted through this integration. The upcoming Windows CI must verify the C++ overlay, provider DLL, NativeAOT decoder and AnyPS5 tests before any preview artifact is considered usable.

The current package reader supports structurally valid, readable debug FIH/NAPS packages with unencrypted CNT metadata and supported raw/stored or Kraken blocks. It does not decrypt retail PFS, SELF/fSELF payloads, or unsupported Kraken entropy modes. A package mounting successfully is not proof that its title will boot or be playable.

## Build

- Trigger: pull requests targeting `main` and manual `workflow_dispatch`
- Runner: GitHub-hosted Windows
- Toolchain: MSYS2 UCRT64 / MinGW-w64 and .NET 10 NativeAOT
- Workflow: apply the upstream overlay, build the ABRJ provider and decoder, build the full AnyPS5 Windows runtime, then run its registered tests
- Preview output: engine binaries, provider DLL, Kraken DLL, patched upstream source, Builder source and license notices
- Artifact retention: 14 days

The manual workflow is restricted to the repository owner and uses no private Core checkout or private tokens.

## Upstream and licenses

- AnyPS5: https://github.com/boykopovar/AnyPS5 (GPL-2.0-only)
- Kraken decoder implementation: https://github.com/pearlxcore/ProsperoPkgTool (MIT)

A distributed derivative containing AnyPS5 must comply with GPL-2.0-only source and notice requirements. Matching patched source and license notices are included with the build artifact.

## Security and scope

- No game packages, firmware, console keys, or private signing secrets are stored in this repository.
- PKG/FPKG file access remains read-only.
- No DRM circumvention, key extraction, or retail package decryption is implemented.
- No Stable release is created by this draft workflow.


## Experimental direct PKG runner

When a Windows preview artifact passes CI, place a legally obtained Debug FPKG beside (or elsewhere on) the disk and run:

```powershell
.\Build-And-Run-Pkg.ps1 .\YourGame.pkg
```

The script invokes the AnyPS5 Relinker with `--app0-pkg`, writes a separate `*-AnyPS5.exe`, and starts it with the original package exposed as `/app0`. Use `-OutputPath <path>` to choose another output, or `-Force` to replace an existing output. It does not extract the whole package. This experimental route requires an unwrapped ELF `eboot.bin` and supported ELF modules; SELF/fSELF and retail-encrypted PKG remain unsupported. The script is a build/launch helper, not evidence of a successful real-game boot.
