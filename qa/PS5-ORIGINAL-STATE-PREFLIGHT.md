# Original hub-state opaque preservation preflight (SOURCE ONLY)
This branch is based on exact QA79 990f3a06d690733037b0b4f07c4e734bacb5f5bd.
Observed original hosted CI 51905930693 freshly created LocalAppData/PS5WindowsHub/hub-state.json (452 bytes); actual schema was not captured.
The separate offline original 0.1.6 Sandbox schema extractor must provide names/types from a verified fresh synthetic baseline before any schema-specific adapter or public build is authorized.
HubStateOpaquePreflight accepts caller-owned bytes from an explicitly approved synthetic shadow copy, performs bounded type-only inspection and verifies exact byte equality against a pinned original SHA. It never opens a path, reads original user data, writes, migrates, maps fields, renames identity, or invokes updater.
Until the real synthetic schema is observed, all fields are opaque and any changed shadow bytes fail. Empty arrays reveal no item schema. Duplicate/case-conflicting or path-like keys fail without exposing values. A passing opaque comparison is not migration, health, signed update or release proof.
HubStateOpaquePreflightQa.RunSynthetic is a source-only test entrypoint, not auto-run. Tests use invented fields only; no actual baseline schema assumed. No workflow added or triggered and no build/publish/OTA action permitted by this checkpoint.
