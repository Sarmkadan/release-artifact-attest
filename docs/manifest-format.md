# Manifest format, version 1

A release manifest is a single JSON document, written in **canonical form**:

- object keys sorted by ordinal (UTF-16 code unit) order, at every level;
- no insignificant whitespace;
- properties whose value is `null` are omitted;
- UTF-8 without BOM.

### Canonical JSON rules

These rules are part of the signed payload. Any change to them bumps `formatVersion`.

Strings:

- `"` is written `\"`, `\` is written `\\`;
- U+0008, U+0009, U+000A, U+000C and U+000D are written `\b`, `\t`, `\n`, `\f` and `\r`;
- every other U+0000 to U+001F, U+007F, U+2028 and U+2029 is written `\uXXXX` with uppercase hex digits;
- `/` is not escaped;
- other characters in the Basic Multilingual Plane (for example `é`, `中`, `～`) are written literally;
- characters outside the BMP (for example emoji) are written as an escaped UTF-16 surrogate pair, `\uD83D\uDE80`,
  again with uppercase hex digits;
- a string containing an unpaired UTF-16 surrogate is rejected with an error; it is never written with a replacement
  character.

Object keys are sorted by UTF-16 code unit (`StringComparer.Ordinal`), so `B` sorts before `a`, and `é` before `中`.
Keys that differ only by case are distinct keys.

Numbers are written as their decimal digits without loss; sizes above 2^53 round-trip exactly.

Timestamps (`createdAt`) are written with the invariant culture, independent of the current culture:
`yyyy-MM-ddTHH:mm:ss`, then `.` and up to seven fractional digits with trailing zeros removed when present, then the
offset as `+hh:mm` or `-hh:mm`. A UTC time is written with the offset `+00:00`, not `Z`; for example
`2026-12-01T10:00:00.123+00:00`. The producer truncates `createdAt` to whole seconds, so the fraction is normally absent.

## Top level

| Field           | Type    | Required | Description |
|-----------------|---------|----------|-------------|
| `formatVersion` | string  | yes      | `"1"`. Readers must reject versions they do not know. |
| `tool`          | string  | yes      | Producer name and version, e.g. `release-artifact-attest/0.1.0`. |
| `createdAt`     | string  | yes      | ISO 8601 UTC timestamp, truncated to whole seconds. |
| `build`         | object  | yes      | Build context, see below. |
| `sbom`          | object  | no       | CycloneDX SBOM reference, present when `--sbom` was supplied. |
| `files`         | array   | yes      | One entry per file, sorted by `Path`. |
| `signature`     | object  | yes*     | Signature over the rest of the document. |

## `files[]`

| Field        | Type   | Description |
|--------------|--------|-------------|
| `Path`       | string | Path relative to the release root, `/` separators, Unicode NFC. |
| `Sha256`     | string | Lowercase hex SHA-256 of the file content. Absent for symlinks, unless the manifest was created with follow-symlinks (see below). |
| `Size`       | number | Size in bytes. Absent for symlinks, unless the manifest was created with follow-symlinks. |
| `linkTarget` | string | Present only for symbolic links: the target exactly as stored in the link, `/` separators, normally relative to the link's directory. |

Empty directories are not entries: a release that contains only empty directories produces an empty `files` array.

### Paths

Paths and link targets are stored in Unicode NFC, so a name written as NFD on macOS and as NFC elsewhere is one entry.
Verifiers normalise both sides to NFC before comparing, so manifests written by earlier versions still match.

On POSIX hosts (Linux, macOS) a backslash is an ordinary file-name character and is preserved literally: a file named
`a\b.txt` is stored as `a\b.txt`, not as `a/b.txt`. Windows hosts treat `\` as the separator and store it as `/`.

Two entries with the same path after normalisation are never allowed. Creation also rejects two paths that differ only
by case (for example `Lib.dll` and `lib.dll`), because they would collide on case-insensitive file systems such as
Windows and macOS. `--allow-case-collisions` accepts them anyway; such a manifest cannot be fully verified on those hosts.

Verification reports a path that is missing from the manifest and present on disk under a different case, or the
reverse, as `renamed (case)` rather than as a separate removal and addition. A case-only rename fails verification
like any other difference.

### Symbolic links

A symlink is an entry like any other, distinguished by `linkTarget`. The link is recorded, not traversed:
a link to a directory is one entry and the files behind it are not listed.

A regular file and a symlink at the same path are different entries. Verification reports a regular file
replaced by a symlink, a symlink replaced by a regular file, or a retargeted symlink as `modified`.

With `--follow-symlinks` (create and verify must use the same setting):

- a link to a file also carries `Sha256` and `Size` of the target content;
- a link to a directory is still recorded without a digest;
- a link that is dangling, or that resolves outside the release root (including through a link in a parent
  directory), makes the command fail with an error instead of producing a manifest or a verdict.

## `build`

| Field                     | Type     | Description |
|---------------------------|----------|-------------|
| `gitCommit`               | string   | Full commit hash of `HEAD` in the source directory. |
| `gitTag`                  | string   | Tag pointing exactly at `HEAD`, if any. |
| `gitDirty`                | bool     | `true` when the working tree had uncommitted changes. |
| `sdkVersion`              | string   | SDK version (`ATTEST_SDK_VERSION`), or `runtime <ver>` from the first `*.runtimeconfig.json` (`framework`, `frameworks` or `includedFrameworks`; `Microsoft.NETCore.App` preferred). |
| `targetFramework`         | string   | From `runtimeTarget.name` in `*.deps.json`. |
| `runtimeIdentifier`       | string   | RID from `*.deps.json` (absent for portable publishes). |
| `assemblies`              | number   | Count of managed PE files. |
| `deterministicAssemblies` | number   | Managed PE files with a `Reproducible` debug directory entry. |
| `nonDeterministic`        | string[] | Paths of managed PE files without that entry. |

## `sbom`

| Field         | Type   | Description |
|---------------|--------|-------------|
| `format`      | string | Always `CycloneDX`. |
| `specVersion` | string | `specVersion` from the SBOM. |
| `fileName`    | string | File name of the SBOM. |
| `sha256`      | string | SHA-256 of the SBOM file bytes. |

## `signature`

| Field       | Type   | Description |
|-------------|--------|-------------|
| `algorithm` | string | `ed25519` or `ecdsa-p256-sha256`. |
| `keyId`     | string | First 16 hex chars of SHA-256 over the DER SubjectPublicKeyInfo. |
| `value`     | string | Base64 signature. Ed25519: 64 bytes (RFC 8032). ECDSA: 64 bytes IEEE P1363 `r||s`. |

The signed payload is the canonical JSON of the manifest **with the `signature` property removed**.
Verifiers must re-canonicalise the parsed document rather than trust the file bytes.

## Versioning

Additive, optional fields may be introduced within version 1 and are forward-compatible.
Readers keep unknown properties at the top level, inside `build`, `sbom` and each `files[]`
entry, and include them in the re-canonicalised signed payload, so a reader that does not
know a field still verifies a manifest signed with it. Any change to required fields, canonicalisation or the signing
payload bumps `formatVersion`.

## Validation

Readers reject a manifest that is valid JSON but breaks any of these rules, with an error that names the entry
(`files[i]`) or the path. Nothing is verified after a rejection.

- every `files[]` element is an object, not `null`;
- `Path` is present and non-empty; it contains no `\`, no NUL character, does not start with `/`, does not start with a
  drive prefix such as `C:`, and no `/`-separated segment is empty, `.` or `..`;
- no two entries have the same `Path` (ordinal comparison);
- `Sha256` is exactly 64 lowercase hex characters, and `Size` is present and `>= 0`, for every entry that is not a
  symbolic link. A symbolic link (`linkTarget` present) may omit both, or carry a valid `Sha256` and `Size` when
  created with follow-symlinks;
- when `signature` is present, `algorithm`, `keyId` and `value` are all present;
- when `sbom` is present, `sha256` is 64 lowercase hex characters and `fileName` is non-empty.
