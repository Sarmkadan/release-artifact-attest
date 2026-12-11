# release-artifact-attest

An offline-first CLI that builds a signed release manifest for .NET publish output - file hashes,
optional CycloneDX SBOM digest, git commit and build environment - and verifies it at deploy time.

## Why

Supply-chain provenance usually means adopting Sigstore, a transparency log and an OIDC identity
provider. Many teams ship to a handful of servers from one CI runner and only need to answer two
questions at deploy time: *is this exactly what we built?* and *which commit and toolchain built it?*
`attest` answers those with a local key pair and a single JSON file. Nothing talks to the network.

## Install

```bash
dotnet pack src/ReleaseArtifactAttest -c Release -o ./nupkg
dotnet tool install --tool-path ./tools ReleaseArtifactAttest --add-source ./nupkg
./tools/attest --version
```

Or run from source: `dotnet run --project src/ReleaseArtifactAttest -- <command>`.

## Quick start

```bash
# once: create a key pair (keep k.pem secret, ship k.pub to deploy hosts)
attest keygen --alg ed25519 -o k          # or --alg ecdsa-p256

# in CI, after `dotnet publish -o ./publish`
attest create ./publish --key k.pem -o release.manifest.json --sbom bom.json

# on the deploy host
attest verify ./deployed --manifest release.manifest.json --pub k.pub
#   signature: Valid
#   added:    backdoor.dll
#   modified: appsettings.json
#   FAILED: deployment does not match the signed manifest

# reproducible-build check: two independent builds of the same commit
attest compare build-a.json build-b.json
```

File names and manifest values are escaped before printing (control characters, line separators, bidi overrides and backslashes become `\uXXXX`-style escapes), so a crafted file name cannot forge a result line in a log.

Exit codes: `0` success, `1` verification or comparison failed, `2` usage or input error, `70` internal error (unexpected exception; set `ATTEST_DEBUG=1` to print its stack trace).

The manifest itself is excluded from scanning when it lives inside the scanned directory; use
`--exclude <name>` for other files that legitimately differ on the host. Excluded files are ignored on both the manifest and the disk side at verify time, so an excluded file listed in the manifest is not reported as removed or modified.

A publish directory with no files left after exclusions is refused by `create` (exit `2`, no manifest written), so a wrong path or an over-broad `--exclude` cannot produce a signed empty release. `verify` likewise fails with `FAILED: manifest lists no files` (exit `1`) for a manifest that lists no files, even if the deployed directory is empty. Pass `--allow-empty` to `create` or `verify` to permit a zero-file manifest deliberately.

## What goes into the manifest

- SHA-256 and size of every file under the publish directory;
- git commit, exact tag and dirty flag of the source directory (`--source`, default: current directory);
- target framework and RID from `*.deps.json`, SDK version from `ATTEST_SDK_VERSION` or the runtime version;
- how many managed assemblies carry the `Reproducible` debug entry (i.e. were built with `Deterministic=true`);
- optionally the digest of a CycloneDX JSON SBOM.

The format is versioned and documented in [docs/manifest-format.md](docs/manifest-format.md).

## Integration tests

`tests/ReleaseArtifactAttest.IntegrationTests` publishes a generated console app with the real SDK, twice, and checks
the manifests `attest create` writes for both publishes. It is not part of the solution and is skipped unless
`ATTEST_INTEGRATION=1` is set, so the default `dotnet test` stays fast and offline.

Requirements: .NET 10 SDK on Linux x64 (the `linux-x64` apphost pack ships with the SDK), and the xunit packages in
the NuGet cache. The first restore of the test project needs network access; the generated app needs no packages.

```bash
ATTEST_INTEGRATION=1 dotnet test tests/ReleaseArtifactAttest.IntegrationTests
```

The generated app is restored once, then published twice with `--no-restore`. The tests cover a deterministic build
(two publishes are reproducible) and a `<Deterministic>false</Deterministic>` build (the assembly is listed under
`nonDeterministic` and the comparison is not reproducible).

## Roadmap

- v0.2: `--json` machine-readable output, glob excludes, manifest-relative SBOM lookup,
  multiple trusted public keys, detached signature files, parallel hashing for large outputs.
- Later, as optional plugins: Sigstore/Rekor transparency log upload, cloud KMS signers,
  container image signing.

## License

MIT - see [LICENSE](LICENSE).
