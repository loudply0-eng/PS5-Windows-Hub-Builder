# Original PS5 Windows Hub release automation — disabled source preparation

This branch is **not live**. No workflow exists here, no signing/transport privilege is granted,
and the existing one-use 0.1.7 workflow, original updater and stable channel are untouched.
No private source, unsigned binaries, or signing secrets belong in this public Builder.

## Reusable pieces prepared

- `build_private.py`: protected owner/main-only build, approved exact private Core commit/tree
  and source archive SHA; historical .NET SDK 8.0.428, Windows Desktop/Core runtime 8.0.34 and
  apphost pins, original single-file EXE and exact embedded DLL/sidecar. Outputs only to fresh
  run-local scratch. It cannot sign, publish, or mark its own build qualified.
- `qualify.py`: original P-256 public key verification, original stable URL and manifest format,
  exact predecessor/signature, strictly increasing version, exact owner protected main heads,
  authenticated completed one-attempt GitHub run + unique encrypted artifact identity and digest,
  receipt + source/tree binding, exact two launcher members. Returns exact unsigned manifest bytes;
  verifies original signer response without changing bytes. It neither contacts services nor signs.

Public Builder: `loudply0-eng/PS5-Windows-Hub-Builder` (1469726932).
Private preservation: `loudply0-eng/PS5-Windows-Hub-Core` (1469726472).
Historical genuine source/provenance retained on private recovery branch:
`recovery/laptop-hub903-safe-source-20261224`, 79c0c57734f11a9c49492dcfc2073838d1101661.
That record contains provenance evidence but is not itself a qualified full future source delivery.
The exact original-0.1.7 one-off build inputs are historical fixed inputs, not an open source route.

## Required activation, once — then routine build/publish can be automatic

1. Preserve exact original launcher source (including changes actually accepted into 0.1.7) in the private
   repository as a new reviewed release source tree; no reconstructed/non-original approximation.
   Protect the private release branch, prove protection on public Builder and private Core, and qualify
   new workflow identity. Current private default main is **unprotected** and contains documentation;
   the private recovery branch is also unprotected. Do not copy/alter it silently or assume existing
   protection applies. The implementation is hardwired to main; if a separately protected release branch
   is used, update exact branch pin after review, not a workflow input.
2. Dedicated protected private-source delivery: only the reviewed Core archive, with exact commit/tree
   and SHA verified by receiver, delivered to the owner-only/public-main-only protected environment.
   No general-purpose source or signer credentials exposed to pull requests, no public plaintext source
   or unsigned binary. Do not reuse the four removed one-off secret chunks or previous one-use QA SSH access.
3. Approved one-version release intent before build: schema `ps5-original-release-intent-v1`,
   builder_commit, core_commit, core_tree, source_archive_sha256, version, previous_manifest_sha256,
   previous_version, release_notes, workflow_id. Stable predecessor must be authenticated at time of intent.
   Run/artifact IDs do not exist yet; the trusted receiver learns them from GitHub after execution and
   binds the one successful, expected dispatch attempt to this immutable intent. No self-referential commit
   pin: reviewed intent is stored outside the commit it pins.
4. Execute the protected hosted-Windows build, then adapt existing isolated original-updater/UI QA for
   this version. Set `isolated_app_acceptance=true` only from actual successful acceptance of the exact
   candidate, including retained original prior state and valid app startup; do not replay unrelated
   older build/UI tests. Then encrypt exact package and exact receipt together with the dedicated
   receiver's pinned recipient cert; place only candidate.cms inside the
   `ps5-original-qualified-VERSION-RUNID` workflow artifact. Scrub owned source/build scratch in an
   always step, including failure/cancellation, before artifact transfer; never print private compiler
   output or upload diagnostics with private source.
5. The private receiver must fetch fresh GitHub responses over authenticated trusted transport, with
   pinned repository/workflow IDs, exact protected refs, dispatch owner and SHA; select exactly one
   expected run and nonexpired artifact; authenticate API-provided artifact digest before extracting.
   It must decrypt the exact CMS in private scratch and validate that the package/receipt were extracted
   solely from that ciphertext. Do not let an external caller supply arbitrary API responses, intent,
   decrypted file paths or qualification claims. The current qualification gate is an offline library,
   not an HTTP endpoint. Reject replay with a durable create-only reservation for the exact release
   intent and current stable predecessor.
6. Retain the proven encrypted OCI original P-256 signer identity. Dedicated service must accept solely
   the authenticated one-version reservation with the generated original manifest hash and package hash,
   verify original SPKI and result, and refuse duplicate/changed/replayed intents. Existing fixed 0.1.7
   function and ephemeral authorization were approved only for that release; do not expand them or
   reuse prior signature. No raw key movement, signing from public workflow, arbitrary-byte signing,
   or signing before package qualification. Scope/enroll a durable isolated release signer separately;
   remove all general signing authority. No signer service is deployed by this branch.
7. Promote exact signed release with previous stable pointer CAS under existing stable channel, verify
   package/manifest/signature public readback as the original updater sees it and retain predecessor
   separately. No partial public pointer transition; no overwrite/downgrade; no forced installs. If stale
   predecessor, conflict or readback mismatch occurs, stop without resigning or overwriting anything.

The already-working original update endpoint remains
`https://updates.mahmoudaljuorany.store/ps5-windows/stable/manifest.json`.
No change to the original installed updater is needed for routine discovery after qualified promotion;
the owner may choose Update within the app. Actual installation, game compatibility and automatic
rollback are distinct gates.

## Scope of verification

Both new Python modules were compiled for syntax in isolation. No live CI dispatch, private secret,
Oracle service/IAM change, promotion, new version or original application modification was attempted.
This is source preparation, not finished automation. Protection, dedicated delivery and authenticated
receiver→signer→stable production activation remain administrative infrastructure work.
