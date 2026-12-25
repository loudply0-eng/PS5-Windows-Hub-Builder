# Windows PKG to AnyPS5 preview

## Run a package

1. Extract the downloaded artifact ZIP to a writable folder.
2. Double-click `Run-PS5-PKG.cmd`.
3. Select a `.pkg` or `.fpkg` file in the file picker.
4. The tool lists package metadata, prepares a per-title folder under `Games/`, relinks the executable to `app.exe`, stages the complete system-library directory and launches it.

You may also pass a package path as the first argument to the PowerShell script.

## Package support boundary

The bundled converter is a separate GPL-3.0-or-later process. It reads supported debug FIH/NAPS packages and builds:

- `source/`: ELF modules and main executable for AnyPS5's relinker
- `app0/`: extracted game assets and unencrypted metadata
- `app.exe`: native Windows PE output
- `libs/`: AnyPS5 patched system PRX files and required Windows support DLLs

Encrypted retail PFS, protected-key acquisition and encrypted SELF payloads are not provided. The bundled Kraken decoder does not implement tANS, RLE or recursive entropy array modes. A package can therefore be rejected before conversion, or fail while a guest module is being prepared. The converter preserves errors instead of claiming that an unsupported package is playable.

This AnyPS5 path extracts the game files into the output folder and can require substantial free disk space. It is separate from Kyty's direct read-only archive path.

## Compatibility

AnyPS5 translates the executable and uses its implemented PS5 system libraries; it is not a complete PS5 console emulator. Games that depend on unimplemented graphics, kernel, networking or title-specific APIs can fail or stop after launch. An `app.exe` being generated proves successful conversion, not that a game is fully playable.

The artifact includes the GPL-2.0-only AnyPS5 source and GPL-3.0-or-later converter source separately. The package converter is not linked into AnyPS5.
