# PS5 Windows Hub — Builder

Public, owner-triggered Windows CI for PS5 Windows Hub.

## Current workflow

`.github/workflows/build-windows.yml` keeps the relinker-only regression build and additionally builds the complete Windows AnyPS5 relinker + system PRX library set and a separate PKG preparation tool.

- Trigger: owner-authored pull requests to `main` and manual `workflow_dispatch`
- Runner: GitHub-hosted Windows runner
- Toolchain: MSYS2 UCRT64 / MinGW-w64
- Upstream source: public AnyPS5 tag v0.1.5, pinned to commit `62bd7dd61e2b8a7a59262c4c145edff549bae5b9`
- Tests: CTest
- Full preview output: Windows relinker, patched system PRX libraries, required MinGW runtime DLLs, the separate `pkg-to-anyps5.exe` converter, a PowerShell PKG picker/launcher, matching source archives, license notices and SHA-256 checksums
- Artifact retention: 14 days

Only the GitHub account `loudply0-eng` can start this workflow in this repository. It has read-only repository permissions and uses no secrets or private-repository token.

## Important limitation

The pull-request and manual CI validate the relinker-only toolchain, the full Windows system-library build and the separate package converter. A successful run uploads a 14-day PKG-preview artifact. The converter accepts only readable debug FIH/NAPS packages: encrypted retail PFS and encrypted SELF are refused, and Kraken tANS/RLE/recursive modes are not supported. It extracts game files into a per-title working directory before relinking. The generated `app.exe` is a native conversion, not a guarantee of game compatibility; unsupported system APIs, graphics and title-specific assumptions can still stop a game.

## Upstream and license

- https://github.com/boykopovar/AnyPS5
- AnyPS5 upstream license: GPL-2.0-only\n- `pkg-to-anyps5` converter license: GPL-3.0-or-later. It is shipped as a separate executable and is not linked into AnyPS5.

Every distributed build derived from AnyPS5 must meet the GPL-2.0-only source and notice requirements. The workflow includes matching source archives and license notices for both programs with the build artifact.

## Security

- No private Core checkout.
- No secrets, signing keys, game files, firmware or console keys.
- Third-party actions are pinned to full commit SHAs.
- Do not add pull-request workflows that execute untrusted code with secrets.
