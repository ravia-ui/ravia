# Selecting a target, restoring dependencies and shipping native assets

[Design conventions](../README.md#m9) · [M9 checklist](../../milestones/m9.md) · [Lane E](../../lanes/lane-e-cli-packaging-devtools.md)

**Scheduled design for M9.0, M9.1E, M9c.1, G4, H4 and M9d.** The contract is one selected target with no unrelated workloads. Commands and property names below are proposed acceptance fixtures.

## Three different developers

| Developer | Example entry point | Must work without |
|---|---|---|
| Controls contributor | `dotnet test solutions/Ravia.Core.slnx -p:RaviaNativeMode=ManagedOnly` | Rust, native binaries, a window server or any mobile SDK |
| App author | `dotnet build MyApp.Windows/MyApp.Windows.csproj -r win-arm64` | Rust, Xcode, Android, Linux packages and other desktop RIDs |
| Engine developer | `dotnet build solutions/Ravia.Linux.slnx -p:RaviaNativeMode=Source -r linux-arm64` | Other OS hosts or mobile workloads |

Provide analogous macOS, iOS and Android entry points. Keep the aggregate solution for integration. A solution only selects roots. MSBuild project references, imported targets and NuGet dependencies must also honor the boundary. Test the transitive graph from an empty package cache.

## When to create a project

In the slice review identify the dependency, compilation, packaging or independent ownership boundary the split enforces. Show the before/after project graph and the consumer that benefits. When a folder inside an existing platform project provides the same isolation, keep the folder.

A Windows host isolates Win32, and optional Windows video can isolate a vendor SDK. Keep clipboard, file dialogs, preferences and tray integration together in the host or one bridge package unless they need separate distribution. Reserved project names do not require empty packages. Treat x64 and ARM64 as asset and test variants of the same managed host.

## Select before restore

1. A split application's shared library declares the existing `RaviaAppRole=Library`. It references portable packages only. Each executable names its own target OS. Its project reference to the shared library must not forward head-only platform, AOT or native flavor choices into portable library selection.
2. In a single-project template, compute the requested subset of target frameworks before the outer restore evaluation. Preserve an explicit all-target build. A desktop-only selection must not evaluate iOS or Android workloads. Retain the existing split template for apps needing arbitrary native source.
3. For desktop, `net11.0` alone supplies no OS identity. Use the requested runtime identifier first. For an ordinary local desktop run without one, infer a supported local RID from the SDK and process, then validate the declared head. On disagreement stop with the requested RID, the incompatible head and an actionable alternative. Never quietly substitute the build machine's ABI for a requested target.
4. Distinguish device, simulator, browser and desktop even when the CPU matches. Retain [Ravia.App props](../../../../src/Ravia.App/buildTransitive/Ravia.App.props) semantics for mobile and browser detection. Use an explicit desktop discriminator. A target selection is no promise that an arbitrary machine can cross-publish NativeAOT.
5. The template imports the [plugin mapping](plugins.md#clean-checkout-and-restore) in the project after role/target declarations. Conditions must be evaluable before any package is downloaded. Verify static graph restore, ordinary restore and IDE project load from a clean clone.

| Head | OS host | Native asset identity | Build runner |
|---|---|---|---|
| MacOS | Ravia.Host.MacOS | osx-arm64 | Apple Silicon |
| Windows | Ravia.Host.Windows | win-x64 or win-arm64 | Matching Windows MSVC runner |
| Linux | Ravia.Host.Linux | linux-x64 or linux-arm64 | Matching glibc Linux runner |
| iOS | Ravia.Host.iOS | Existing iOS package with device or simulator slice | Mac with requested workload |
| Android | Ravia.Host.Android | Existing android-arm64 package | Android SDK/NDK runner as required |
| Web | Existing Web or WebGpu head | Existing browser assets only | Browser parity runner |

Start with [the two ARM64 runners](../../lanes/README.md#desktop-machine-queues). Build, pack, restore and test each ARM64 head with the x64 artifacts absent from the feed. Keep each x64 target in the intended matrix with an explicit pending status. Never substitute an ARM64 asset for x64 or advertise x64 support based on a cross-build. When each x64 machine arrives, run the inverse isolation test and recheck affected ARM64 scenarios after shared changes.

Treat osx-x64 and android-x64 as separate evidence requests. Do not select either by assuming that a 64-bit OS supports every CPU.

## Native mode contract

| Mode | Dependency owner | Failure behavior |
|---|---|---|
| ManagedOnly | No native compilation or staging. Portable tests can use fake renderers. | Reject native operations and native publish with an instruction to select Prebuilt or Source. |
| Prebuilt | NuGet package for the selected RID and engine variant. Default for application consumers. | Report missing package, incompatible ABI or missing asset before launching. Never fall back to Cargo silently. |
| Source | Explicit native target for framework development. Preserve the repository's existing source-build entry points. | Validate selected toolchain and exact outputs. Missing native compiler blocks only this target. |

Keep `Ravia.Gpu` usable as a binding assembly in all three modes. Move the current [Cargo invocation](../../../../src/Ravia.Gpu/Ravia.Gpu.csproj) and global [copy and link rules](../../../../Directory.Build.targets) behind explicit consumers. Route mobile native targets through their existing mobile owners. Windows should have a direct MSBuild or CLI path requiring no Bash setup for the ordinary application developer.

Replace unconditional desktop Apple dependencies in [Ravia.App](../../../../src/Ravia.App/Ravia.App.nuspec) and, together with F, [Ravia.Three](../../../../src/Ravia.Three/Ravia.Three.nuspec). Keep portable metadata free of unconditional concrete hosts. Put the selected host and engine references in the executable's evaluated graph. A metapackage depending on all adapters fails isolation even if publish later discards unused files.

## Staging and invalidation

Cache identity includes target triple, RID, configuration, ABI version, source inputs, engine flavor and software feature. Give concurrent variants separate output directories. Ordinary desktop debug loads the selected dynamic library. NativeAOT links the selected static library and its OS dependencies once. Keep current mobile packaging and symbol retention tests. Never ship duplicate engine images.

Use a dirty output directory as a regression fixture. Build normal → Three → normal, then software enabled → disabled → enabled. Verify actual binary identity, symbols and loaded path after each switch. Preserve rejection of unsupported Three and software combinations. A stale desktop dylib in the workspace must not enter an Android or iOS package.

## Test projects and CI

| Level | Proof | Negative control |
|---|---|---|
| Portable | Core, generator and control unit tests | Remove Rust and all mobile workloads. Assert no native build command ran. |
| Fake host | Inject fake time, window, presenter and service registry | Force missed wake, duplicate callback and late teardown cases. |
| Native headless | Run [RaviaTestHost](../../../../src/Ravia.Testing/Host/RaviaTestHost.cs) with local engine and real layout | Remove native asset. Fail clearly instead of accepting fake layout. |
| OS | Shared scenario in [hosting](hosting.md) and [surface matrix](surfaces.md) | Remove a required provider and force software fallback separately. |

Collect evaluated project references, packages in project.assets.json, compiler inputs, copied assets and native link inputs. Assert absence of foreign adapters and exactly one selected engine for native runs. Inspect test projects too. Split the broad [existing test graph](../../../../tests/Ravia.Tests/Ravia.Tests.csproj) incrementally and preserve test discovery counts and coverage denominators.

Each machine reports revision, target RID, OS and CPU, SDK and Rust versions, ABI, renderer feature set, package versions, artifact checksums and test logs. M9d aggregates only matching revision and compatible configuration. Reject a mixed revision before packaging. Rebuild consumers from a clean feed, execute on matching machines, then record results in [M9 §3](../../milestones/m9.md#3-order-and-next-step). Continue full repository CI, NativeAOT, docs and cleanup gates. A partial local run never certifies the release matrix.
