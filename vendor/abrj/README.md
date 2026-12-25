# ABRJ source-backed PS5 package provider

This folder builds a Windows DLL that exposes a stable C ABI for read-only PKG/FPKG access. The provider opens the original package, builds a virtual /app0 index, and serves stat, directory enumeration and positional read_at requests without writing an extracted application tree.

## Build

The parent Windows workflow uses MSYS2 UCRT64 / MinGW-w64:

    cmake -S vendor/abrj -B build-package-provider -G Ninja -DCMAKE_BUILD_TYPE=Release
    cmake --build build-package-provider --parallel 2

The output is ABRJPackageProvider.dll. The provider looks for ABRJKrakenDecoder.dll beside the host executable; without it, only package blocks readable without a decoder are accepted.

## C ABI

The exported API is declared in include/abrj/package_provider_abi.h. It passes only fixed-width integers, UTF-8 strings, pointers and opaque handles. No C++ containers or standard-library objects cross the DLL boundary.

## Supported scope

The current reader supports structurally valid, readable debug FIH/NAPS packages with unencrypted CNT metadata. Retail/encrypted outer PFS, SELF decryption and unsupported Kraken entropy variants are rejected. Successful package mounting is not proof that a game will boot.

## Provenance

The parser and C ABI source are maintained in the ABRJ PS5 Engine Core workspace and vendored here so the public Builder workflow can produce the matching provider DLL alongside the AnyPS5 runtime. PS5 package files, firmware, console keys and proprietary game data are not included.
