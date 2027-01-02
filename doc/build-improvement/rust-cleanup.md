# Rust disk hygiene per validation run

**Contract. Implemented by the [DX1.1 design](dx1-1.plan.md), [verified](evidence.md#dx-w1-main-review) before commit.** [Build lane](lanes/lane-a-build.md) · [Verification](evidence.md) · [Worktrees](lanes/README.md#worktrees-and-capacity)

**Decision, 2026-12-27.** Each validation run removes its own Rust build and temporary files before it returns. This supersedes the earlier proposal to keep Cargo build outputs warm across runs. Reuse compatible outputs within a run. Keep unaffected tasks fast by avoiding unnecessary Rust builds.

## W5.2 developer cache

**Implemented (opt-in via `RAVIA_DEV_CACHE=1`; verified by DX3 W5.2 independent verification before the combined W5 full run).** Every run's disposable scratch (`artifacts/rust-runs/<id>` and `/tmp/ravia-run-<id>`) remains disposable with `0` residual bytes, and `native/target` remains managed by `tools/validation/cleanup.py`. Only explicitly registered, content-validated developer build artifacts (`tools/validation/developer_cache.py` + `developer_cache_io.py`, keyed by Stamp v2 in `tools/ravia-native-stamp.py`) are retained between eligible top-level focused commands (`make test-lane`, `make test-native-layer`, and deferred eligible checks inside `make quick`). `AGENTS.md` Build Hygiene reflects this contract.

- Use a separate ignored, worktree-local `artifacts/rust-developer/` store. Never share with `artifacts/rust-kept`, reference feeds or other worktrees. No cached reports, coverage hits, credentials, temporary paths or process locks. Use the existing worktree lock, canonical ownership checks and run IDs. Materialize copies or copy-on-write clones, never writable hard links into a retained entry.
- Under the lock, validate inputs before reuse and recheck them before publication. Once writers stop, register a separate unpublished staging directory under the developer store before copying validated outputs. Leave the two scratch roots in `cleanup.py` unchanged. Keep a separate recovery record across `finish()`, which deletes those roots. Only after command and cleanup succeed, publish the complete entry atomically and clear its record. Test interruption before and after the rename. Reject incomplete, modified or incompatible entries. On failure or cancellation discard unpublished staging, preserve the original error and retain the prior valid entry. Treat unsafe ownership as a hard failure. Never follow links outside owned storage.
- Start opt-in with `RAVIA_DEV_CACHE=1`. Keep `RAVIA_DEV_CACHE=0` as a bypass after promotion. Only the outer eligible command can grant access. Default off for unsupported hosts. Full gates, including their nested focused commands, always bypass the store. A bypass must use clean inputs even if a cached library was previously staged in `bin`.
- Provisional retained limit **4 GiB per worktree** across entries, configurable down to zero. Account for all retained files. At the next eligible command enforce a reduced limit before lookup. Zero purges inactive entries and bypasses reuse. Evict least recently used inactive entries under the lock before admitting another. Skip publishing oversized entries. Discard abandoned staging through existing recovery rules. Report retained bytes separately from the required zero disposable residual.
- `make disk-usage` shows retained bytes. `make clean-temp` preserves valid entries. `make clean-dev-cache`, `make clean` and approved worktree removal purge only that worktree’s owned cache under the lock. Preserve explicit build outputs on a cache-only purge. An incompatible schema or unsafe hit disables reuse for its scope until repaired. Return to the disposable path without rerunning failed tests.

## 1. What counts as a run

A run is one top-level repository validation command, including all nested Make, MSBuild, Cargo, bindgen, coverage, sample and smoke stages. Apply the same cleanup to standalone repository gates that invoke Rust. A parent can group dependent gates into one run. The outer owner cleans after the last consumer exits. Read-only previews leave nothing behind.

Bare Cargo invocations outside that workflow have no automatic repository cleanup hook. Document the managed entry points for agents. A requested build or package may keep its explicitly requested deliverable. Validation-only copies are disposable.

| Scope | Policy |
|---|---|
| Cargo outputs | Remove run-owned debug, release, incremental, fingerprint, dependency, build-script and example outputs for default, Three, no-software, mobile and M6b configurations. |
| Instrumentation | Remove run-owned LLVM coverage target trees, raw profiles, merged profile data and temporary reports after recording required results. Never import hits from a previous run. |
| Tool and platform scratch | Remove temporary Cargo JSON and error logs, generated binding scratch, native staging copies, mobile archives, extracted bundles and temporary directories created by the run. |
| Requested builds | `make build*` keeps its Cargo tree in `artifacts/rust-kept` until `make clean`. Gates never read it. |
| Explicit outputs | Keep only requested deliverables and the small agreed evidence record. Copy these outside the disposable root before cleanup. Record their destinations and sizes. |
| Packaged apps | Exception: `.app`, `.apk` and `.aab` files, and NativeAOT executables published with `KEEP_AOT_PUBLISH=1`, under `samples/*/bin` are managed publish outputs. They stay until the next publish or `make clean-temp`. |
| Outside ownership | Leave existing unowned outputs, other worktrees, user files, shared Cargo registry and Git downloads, SDKs and toolchains untouched. Report legacy disk use separately. |

## 2. Establish ownership before writing

1. Allocate a unique private scratch root for the current worktree and run. Register its ownership and cleanup handler before starting tools. Give child processes the same run ID and separate target directories by configuration. Serialize writers within a worktree.
2. Trace the entire output path. [The Cargo wrapper](../../tools/ravia-cargo-build.sh#L195) clears an inherited `CARGO_TARGET_DIR` unless `RAVIA_CARGO_TARGET_DIR` is supplied. [The MSBuild coalescer](../../src/Ravia.App/msbuild/Ravia.Native.SourceBuild.proj) sets its own paths. [Make](../../Makefile) also overrides or unsets Cargo target paths. Propagate the same run scope through all three, including nested tests and mobile build scripts.
3. Audit hard-coded consumers before redirecting paths. [Native mode tests](../../tests/Ravia.Integration.Tests/LaneEM9IsolatedBuildsAndNativeModesTests.cs#L688) inspect real libraries under `native/target`. Keep producers, staged outputs, linkers and tests consistent. If a fixed path cannot be isolated safely, use a private checkout or stop with the conflicting path. Never empty a pre-existing directory to claim it.
4. Keep a manifest of owned paths, including scratch outside the root. Resolve paths safely, reject symlink escapes, empty paths, unowned directories and paths belonging to a sibling. Do not sweep `/tmp/ravia-*`, invoke a workspace-wide clean or infer ownership from a name or timestamp.

## 3. Finish on every exit path

- On success, child failure or handled interruption, stop and wait for children, close files, save the evidence, then clean owned paths in a finally block or shell trap. Do not rely on a separately invoked `make clean-temp`.
- Preserve the original failure. If cleanup alone fails, fail the run and report the exact residual paths and bytes. Never mark an incomplete cleanup green.
- An uncatchable kill or power loss can bypass finalizers. On the next managed run in that worktree, recover only previously registered abandoned roots after proving there is no active owner or writer. Leave uncertain paths untouched and flag them. `make worktree-remove` repeats this check first.
- Include cleanup elapsed time in the final duration. Record peak bytes, bytes reclaimed, residual owned bytes and retained outputs. The target is **zero disposable Rust bytes after every completed run**.

## 4. Proof before rollout

| Exercise | Required observation |
|---|---|
| Two consecutive runs including default, Three, no-software, M6b, coverage and available mobile targets | No accumulated disposable artifacts. Repeated Rust build cost is visible. |
| Parent with several dependent gates | Later consumers still find the correct library. Cleanup runs once at the end. |
| Failed Cargo build, failed managed test and handled cancellation | Original failure is visible. No run-owned scratch remains. |
| Simulated abandoned run, live sibling and unrelated pre-existing file | Recover the abandoned root only. Sibling and unrelated files remain unchanged. |
| Unsafe path or undeletable owned file | Refuse unsafe deletion. Report the cleanup failure and block handoff. |
| Isolated managed edit | No Cargo invocation and no Rust output. |

These are lifecycle checks within DX1.1 and DX1.6. They supplement the [selector failure scenarios](dx1.plan.md#6-blocking-scenarios).
