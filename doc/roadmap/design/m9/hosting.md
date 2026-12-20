# Host boundaries and macOS extraction

[Design conventions](../README.md#m9) · [M9 checklist](../../milestones/m9.md) · [Lane D](../../lanes/lane-d-hosts-bridges-plugins.md)

**Scheduled design for M9.0, M9.1D, G2 and H2.** The dependency direction and one host per OS are agreed. Project names, adapter signatures and migration mechanics below are proposals. Prove them before issuing a shared base.

## Start with a working application

Build a fixture with a shared component library, a desktop executable and a fake host. The main window contains an editor, a button opening a second window and a live counter. Each window owns its selection and focus. A worker posts one change to the second window while the first is idle. Close the second window with another change queued. The first must remain usable and a subsequent idle interval must produce no frames.

Run the fixture against the existing macOS code before moving it. Capture the call order, metrics, thread identity, frame count, wake count and teardown trace. Repeat under the extracted Mac host, the fake and eventually both new hosts. Use the same component library binary for the portable fixture.

## Dependency direction

Arrows are compile-time references. A provider implements interfaces owned by its consumer. The application executable composes them once.

```mermaid
flowchart TD
    Head[Selected executable] --> UI[Shared application]
    Head --> OS[One concrete OS host]
    Head --> Adapter[Selected optional plugin adapter]
    Adapter --> API[Portable plugin API]
    UI --> API
    UI --> Controls[Ravia.Controls]
    Controls --> Core[Ravia]
    API --> Core
    OS --> Host[Ravia.Host]
    Host --> GPU[Ravia.Gpu]
    GPU --> Core
    Host --> Core
    Core --> Bridge[Ravia.Bridge]
```

| Boundary | Owns | Dependency check |
|---|---|---|
| Ravia and Ravia.Bridge | Components, input semantics, service slots and portable data | No concrete window, adapter or SDK package. Keep host extensions typed. |
| Ravia.Host | ComponentScene, FrameLoopController, scheduling policy, renderer selection, recovery and common window bookkeeping | No AppKit, Win32, Wayland or concrete presenter type checks. |
| Ravia.Gpu | ABI types, managed submission and context wrappers | Compiles without invoking Cargo. No window manager dependency. |
| Ravia.Host.MacOS / Windows / Linux | OS pump, lifetime, native window, input translation, presenter, accessibility and native view attachment | Exactly one desktop implementation in an executable. Share it across CPU architectures. |
| iOS / Android heads | Existing native lifecycles, display drivers, touch and overlays | Reference shared runtime directly. Never acquire a desktop host transitively. |
| Optional adapters | SDK integration, service or native view factory | Depend on public contracts and selected host when needed. The host can run without them. |

At M9.0 list existing exceptions in portable sources, including shortcut policy and external texture release. Test each exception before moving it. Keep platform-independent helpers portable. Guard new project references and new concrete OS imports in shared directories. Use evaluated project graphs and packed-consumer assets to catch transitive edges.

## When to add an abstraction

Name the actual OS behavior or resource lifetime that differs and show where it enters the existing contract. Prefer an existing provider, an optional capability or a concrete helper before adding an interface. A fake for tests alone does not justify a public abstraction. Record the production caller, differing backend behavior and failure case in the slice review.

Window management, native surfaces, input translation, accessibility and system services have OS boundaries. Keep FrameArena, FrameBuilder, ComponentScene, layout, animation, renderer selection, input routing and style resolution shared and concrete. For example, isolate how the event pump waits while retaining one scheduling policy. Compare the same warmed trace before and after extraction for steady-state allocations, idle wakes and frame cost.

## Extraction map

| Existing entry point | Change | Compatibility proof |
|---|---|---|
| [RaviaApp.Run and RunCore](../../../../src/Ravia.Host/RaviaApp.cs) | Delegate interactive startup to a selected provider. Preserve common CLI parsing, exit codes and scene setup. | Compile existing direct Run and builder consumers. Run interactive and smoke paths. |
| [Builder extensions](../../../../src/Ravia.Host/RaviaApp.Builder.cs) | Move Mac bridge options and failure dialog defaults to the Mac package. Keep the extension namespace for callers. | Existing UseMacOsBridge source compiles with the Mac reference. Explicit reporter wins. |
| [Window backend](../../../../src/Ravia.Host/INativeWindowBackend.cs) | Move Objective-C pool push/pop inside Mac dispatch. Keep OS scope cleanup stack-bound on error and early return. | No ObjCRuntime in shared assembly. Check autorelease behavior through repeated input. |
| [Mac window manager](../../../../src/Ravia.Host/MacOS/MacOsWindowManager.cs) | Separate shared policy for pending work, dispatch and timeout from OS event waiting. Keep AppKit window ownership in the adapter. | Multiple windows sleep on one OS pump and accept cross-thread wakeups. |
| [CPU frame renderer](../../../../src/Ravia.Host/CpuFrameRenderer.cs) | Query presenter buffer accounting through a contract. Preserve actual allocation and reporting semantics. | One-buffer fake and Mac double-buffer counts agree with the baseline. |
| [Smoke checks](../../../../src/Ravia.Host/RaviaApp.SmokeCheck.cs) | Keep shared measurements and assertions. Delegate GUI detection, window creation and native probes. | Headless runs cannot satisfy window evidence. Forced CPU never initializes a GPU. |

Inventory public type identities, internal friend access, package IDs and source-generated startup before moving files. A C# partial type cannot span the proposed assemblies. Move OS-only builder helpers into separate extension classes. Keep a single RaviaApp definition. Do not mask a dependency cycle with a type forwarder to an assembly that references the forwarding assembly.

## Selecting the provider

**Proposed API.** The explicit path accepts a platform instance at startup. Templates generate that call in the head. For existing two-argument Run consumers, prototype a head-only generated module initializer that installs one default provider before Main. Keep the underlying runtime API usable without the initializer. Restrict generation to the selected executable and test projects that opt in. Never scan loaded assemblies.

| Situation | Expected outcome |
|---|---|
| Explicit provider | Use it for this run. No mutation of other test hosts. |
| Legacy Run with one generated provider | Invoke the provider and preserve existing return codes. |
| Headless host | Supply fake services and renderer. No desktop registration needed. |
| Interactive executable without a provider | Fail with project, target RID and missing host reference before opening a window. |
| Two automatically selected providers | Fail the build with both package IDs. Never depend on module initialization order. |

Prove a source app, packed app, direct project reference, embedded view and NativeAOT publish. An existing binary that references moved public types needs a separate compatibility decision. Record the supported upgrade path and any breaking change in milestone §5 before removing the old entry point.

## Running and closing a window

1. On the UI thread, create the application pump and per-window backend. Publish logical dimensions, physical dimensions and DPI as one snapshot. Choose renderer policy using the [surface guide](surfaces.md).
2. Construct per-window service scope, scene, arena, controller and presenter. Bind callbacks once. Complete [plugin configuration](extensions.md) before constructing the root. Unwind partially built resources in reverse acquisition order on failure.
3. Translate native events into the current input contracts. Queue hot callbacks using existing typed IDs. A wake signals pending work. Recheck pending work across the transition into a blocking wait so a concurrent post cannot be lost.
4. Step only dirty windows or windows with deadlines. The earliest animation or recovery deadline bounds the wait. Use an indefinite wait when none exist. A DPI change in one window must never change another's hit tests.
5. On close, reject new posts, cancel window work, detach input and views, release presentation resources while handles are valid, then release the OS window and registry entry. Drain or discard late callbacks by window identity and generation. A second close is harmless.

Preserve embedded and mobile lifecycle drivers. They may own the event loop externally. Never start a nested desktop pump inside a mobile or embedded view.

## Shared host conformance

D maintains one versioned set of scenarios and expected observations. Run deterministic cases with the fake and the extracted Mac host at M9.1. G and H run the same cases against each supported RID and display backend as they land. Run applicable lifecycle and input cases through mobile drivers. Keep OS-specific event injection in test adapters.

Cover open and close, activation and focus loss, keyboard and IME, DPI and resize, pointer dispatch, idle wait and wake, surface recovery, native service registration and overrides, late callbacks, resource disposal and zero warmed managed allocations. Record case ID, suite revision, backend, RID, actual observation and pass, failure or pending status. An unavailable optional feature must exercise its declared fallback. Missing hardware remains pending.

A new shared behavior needs a shared test. Reproduce divergence there before changing a contract. Never weaken a common expectation in one port to get a green result. At M9d rerun on matching revisions and require all applicable cases to pass.

## Blocking tests and handoff

Extend [frame loop tests](../../../../tests/Ravia.Tests/FrameLoopControllerTests.cs), [multi-window tests](../../../../tests/Ravia.Tests/LaneDW2MultiWindowAndFileDropTests.cs) and [input isolation tests](../../../../tests/Ravia.Tests/SurfaceInputIsolationTests.cs). Force a post while entering sleep, focus loss during composition, a late callback after handle reuse and a presenter failure after the window opens. Verify no lost wake, no stale edit, one disposal and zero warmed managed allocation.

D records the before/after Mac trace, retained public API list and startup compatibility decision. A supplies the handle contract, E proves restore isolation and the coordinator records the integrated revision in [M9 §3](../../milestones/m9.md#3-order-and-next-step).
