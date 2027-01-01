# DX2 target architecture and test execution

**Proposed end state after Stage 3.** [Plan](dx2.plan.md) · [Delivery checklist](milestones/dx2.md) · [Evidence](dx2-evidence.md) · [Ownership](lanes/README.md)

**[Canonical Ravia architecture](../02-architecture-and-rendering.md#canonical-ravia-architecture)** · The seven logical layers and [independence rules](../02-architecture-and-rendering.md#independence-rules) govern DX2. The diagrams here specify how to realize them while preserving public APIs and one shipped native library.

Use the first three diagrams to decide **where code belongs**. Use the [execution diagram](#execution) and [area inventory](#areas) to decide **which checks may overlap**. The first three show dependency direction. The last shows prerequisite order. A product dependency almost never requires waiting for the dependency's tests to finish.

## Layer ownership

| Canonical layer | DX2 responsibility and ownership | Independence proof |
|---|---|---|
| Applications | Apps and samples choose hosts, renderers and plugins. Keep composition here and in the host or façade. | Change one app without selecting framework unit suites. |
| Controls, Maps, Video and other plugins | Each feature owns its state, policy and portable API. An adapter owns the intersection of explicitly joined features or platforms. | Run a feature with its own prerequisites and no unrelated feature. Test the adapter separately. |
| Ravia UI Runtime | Ravia owns components, state, styles, input and arena allocation. | Run arena and input cases without Controls, GPU, a host or samples. |
| Rendering Contracts | Managed packet and viewport definitions, matching C ABI, Rust geometry and frame types, and solver metric interfaces. Define handle lifetime, invalidation and error semantics here. | Check layouts, symbols, validation and borrowed lifetimes. Exercise metrics with fakes. A shared definition change reaches both producers and consumers. |
| Layout, Typography, Images, GPU and Software | Solver, font and image services, paint operations and concrete renderers. Cache and resource implementations stay with their owners. | Solve without real fonts or images. Run software without GPU. Verify integration through the façade. |
| Platform Abstractions | Narrow surface, device, font fallback, image decoding and device-service contracts. Use existing Bridge interfaces for managed services and target-neutral capability seams at native owners. | Exercise portable callers with a fake. Verify target-specific imports cannot leak into portable contracts or sibling implementations. |
| OS and graphics implementations | Target-specific host and adapter code, OS handles, native linkage and graphics API selection. | Verify each target independently. Shared Apple changes reach macOS and iOS. A private macOS change does not automatically select iOS. |

**Physical ownership matters.** A logical contract can live next to its consumer. For example, the runtime writes a packet, the solver owns its metrics interfaces and the façade supplies borrowed adapters. Track contract files and symbols separately from private implementation inside the same project. A mixed file takes the wider route unless the change is provably private. Avoid duplicate packet definitions or a universal platform package. Keep the thin host's composition code separate from reusable platform services.

## Managed architecture

Solid arrows point from a consumer to a dependency. Dashed arrows cross a runtime boundary. These are allowed directions with representative edges. Check exact project, target and feature edges in the evaluated build. Compiler, generator and analyzer inputs belong to the build graph even when their assemblies never ship.

```mermaid
---
config:
  flowchart:
    nodeSpacing: 22
    padding: 9
    wrappingWidth: 140
---
flowchart TD
    App["Application or sample"]
    Views["Controls, Navigation,<br/>RichText, A2UI"]
    Features["Maps, Three, media<br/>and device APIs"]
    Adapter["Selected plugin adapter"]
    Platform["Desktop or mobile host"]
    Host["Ravia.Host"]
    GPU["Ravia.Gpu bindings"]
    Core["Ravia · arena, render,<br/>input, style"]
    Bridge["Ravia.Bridge contracts"]
    Native["ravia_native<br/>one shipped engine"]
    App --> Views
    App --> Adapter
    App --> Features
    App --> Platform
    Adapter --> Features
    Adapter --> Bridge
    Views --> Core
    Features --> Core
    Platform --> Host
    Host --> GPU
    Host --> Core
    GPU --> Core
    Core --> Bridge
    GPU -. C ABI .-> Native
```

**Read from the bottom up for capabilities.** OS facilities supply device and surface operations. The native engine exposes graphics and layout through the existing C ABI. A thin host connects these operations to portable frame data. At runtime the app renders a frame, the host submits it through GPU bindings, then the native engine validates, lays out and presents it. At compile time the binding consumes Ravia's packet types. Adding a reverse import in Ravia would create a cycle.

**Placement rule.** Put portable state in its feature, shared frame vocabulary in Ravia, OS registration in an adapter or host, and engine-independent tooling in build-time projects. Keep concrete features, hosts, test harnesses and samples out of the core. Tests and samples consume production code. Production assemblies never import test projects. The existing Web host and adapters use their own path. No new Web backend is required.

## Native architecture

**DX3 transition.** The diagram below records DX2 and remains applicable through W4. Use the [W5.1 target graph](dx3.plan.md#unified-engine) for the next migration. The façade will compose both renderers and Three, with the Three adapter outside the generic GPU crate. The seven logical layers and independent test selection still apply.

Every box beginning with `ravia_` is an internal Rust package or the existing façade. Only the façade owns exported C calls, context identity and error translation. Compile and test a package with its prerequisites. A downstream engine, managed consumer or sample must never become its test dependency.

```mermaid
---
config:
  flowchart:
    nodeSpacing: 22
    padding: 9
    wrappingWidth: 140
---
flowchart TD
    F["ravia_native · ABI and composition"]
    L["ravia_layout"]
    T["ravia_text"]
    I["ravia_images"]
    G["ravia_gpu"]
    S["ravia_software"]
    P["ravia_paint"]
    D["ravia_frame"]
    M["ravia_geometry"]
    H["ravia_three"]
    OS["OS graphics + wgpu"]
    Fonts["Target font APIs"]
    Codec["Target image APIs"]
    F --> L
    F --> T
    F --> I
    F --> G
    F -->|software enabled| S
    F -->|three| H
    G --> T
    G --> I
    S --> T
    S --> I
    G --> P
    S --> P
    G -->|three| H
    G --> OS
    T --> Fonts
    I --> Codec
    T --> D
    I --> D
    L --> D
    L --> M
    P --> D
    P --> M
    D --> M
```

Geometry owns boxes, placement and snapping. Frame owns packet types and validation. Paint owns shared transforms. Both renderers use Text and Images directly for borrowed service types. The façade coordinates font registration for SVG and resolves Three handles. These responsibilities create no Text-to-Images or GPU-to-façade dependency. The façade supplies borrowed text and image metrics to the solver and prepared frame inputs to the renderers. Tests substitute deterministic providers. OS imports stay in the target-specific implementation that needs them. Text and image crates own any leaf platform linkage they use. Software excludes GPU and wgpu. Three and software remain feature-dependent. Preserve default, Three, software opt-out, static and dynamic variants. Stages [2](dx2.plan.md#4-stage-2--enforce-the-layer-boundaries) and [3](dx2.plan.md#5-stage-3--separate-services-and-platform-plugins) define extraction order, symbols, feature coverage and linking checks.

## Plugin boundaries

```mermaid
---
config:
  flowchart:
    nodeSpacing: 22
    padding: 9
    wrappingWidth: 140
---
flowchart TD
    WebMap["MapLibre.Web"] --> Web["Web renderer"]
    WebMap --> Provider["MapLibre provider"]
    Provider --> Maps["Maps · projection, GPX, tiles"]
    Provider --> Viewport["Ravia viewport contract"]
    Maps --> Core["Portable Ravia"]
    Viewport --> Core
    Legacy["Android host package"] --> VideoAdapter["Video.Android"]
    Legacy --> Lean["Host.Android.Core"]
    LeanApp["Source app without video"] --> Lean
    VideoAdapter --> Lean
    VideoAdapter --> Video["Video API"]
    Video --> Core
    Lean --> Host["Ravia.Host"]
```

For Maps, a provider can supply a frame through a generic viewport. The GPU owns texture safety, import and retirement. It cannot depend on tile, marker or camera policy. Preserve existing Web wire identifiers. For Android, Core has no edge to Video or to the compatibility host. The original host package still restores Video. Require separate clean source and clean feed proofs. Other plugins can consume narrow platform hooks when necessary. Inventory legacy host edges individually before claiming a lean build.

## Execution

Here arrows mean **an output must exist before its consumer starts**. This example shows a mixed change after extraction. Each build box represents the relevant build steps, including compiling the selected tests. Shared outputs can be reused only within a compatible run. Omitted restore, analyzer and fixture dependencies still apply.

```mermaid
---
config:
  flowchart:
    nodeSpacing: 22
    padding: 9
    wrappingWidth: 140
---
flowchart TD
    Repo["Repo analyzer"] --> R["Bridge and Ravia"]
    Repo --> K["Ravia.Compiler"]
    R --> RT["Runtime tests"]
    R --> Nav["Navigation"]
    Nav --> C["Controls"]
    K --> C
    C --> CT["Control state tests"]
    R --> M["Maps"]
    K --> M
    M --> MT["Projection and GPX"]
    M --> Stress["Polyline stress"]
    M --> ML["MapLibre"]
    K --> ML
    ML --> Fake["Fake provider tests"]
    Gen["A2UI generator"] --> UI["A2UI"]
    C --> UI
    UI --> KT["Compiler tests"]
    K --> KT
    N["Geometry"] --> NT["Geometry tests"]
    N --> Frame["Frame and layout"]
    Frame --> LT["Fake metrics tests"]
    A["Sample inputs"] --> Pub["Isolated AOT publish"]
    Pub --> Check["Verify artifact"]
    Check --> Smoke["Exclusive smoke"]
```

Edges include transitive paths for readability. [Compiler tests](../../tests/Ravia.Compiler.Tests/Ravia.Compiler.Tests.csproj) need the full join of Ravia, Navigation, A2UI, its generator, the Ravia compiler and the repository analyzer. The [repository analyzer](../../Directory.Build.targets) also applies to other managed branches where enabled. Building the compiler alone releases no test suite.

Control tests can begin once their inputs exist, even if runtime tests are still running. Neither the Maps stress test nor projection results block fake providers. A projection edit still selects dense stress at task scope because [simplification calls projection](../../src/Ravia.Maps/Gpx/PolylineSimplifier.cs#L59). A Rust-only selection can omit the entire managed graph. A sample's inputs include its actual managed and native prerequisites. A timed smoke also waits for exclusive access. Merge coverage after every expected contributor in the same configuration finishes. The final verdict waits for all required jobs and cleanup.

### Areas

This table accounts for all 59 module IDs in [the planning snapshot](../../tools/validation/modules.json) at `8e20e28d`. It groups owners for reading. Each row may produce many independent jobs. Expand each module by evaluated project, test identities, mode, feature, platform, fixtures and resource needs. Regenerate the inventory at DX2.0 and validate it against discovery at 1.0. Unknown work widens validation and stays serialized until classified.

| Area and manifest IDs | Smallest useful check when available | Wider work and isolation |
|---|---|---|
| Runtime · `engine`, `testing`, `diagnostics` | Arena, UTF-8, scale, input or style cases | Separate recording fakes from real rendering, global state and allocation checks |
| UI · `controls`, `a2ui` | Navigation, Controls, RichText, Fx, Lottie, A2UI logic and generator cases by owner | Render, generated consumer and exhaustive color checks separately |
| Maps · `maps` | Projection, GPX, cache, simplification and fake provider checks | Separate dense stress, native decode, live provider, texture lifetime and browser parity |
| Storage and interop · `sqlite`, `rust-bindings` | Generator and binding logic | Private database, native assets, bindgen fixture and query/render consumer |
| Native · `native-engine`, `gpu` | One package and feature set, or managed ABI checks | Frame parity, layout, images, fonts, paint, software, device and surface checks by owner |
| Three · `three`, `native-three`, `three-reference`, `model-optimizer` | Math, loaders, add-ons or model tools | Private process for mutable defaults, separate orbit stress, native producer and reference comparisons |
| Host · `host`, `host-desktop`, `host-android`, `host-ios`, `mobile-tools`, `surface-timeout-verification` | Lifecycle and input contracts by platform | Reserve device, window or display as needed. Record manual checks explicitly |
| Plugins · `video`, `device-features` | Essentials, audio, billing, camera, notifications, video and WebView logic by feature | Adapter by OS, device permissions, real playback, lifecycle and omission consumer |
| Web · `web`, `web-harness` | Tree, patch or adapter tests | WebGPU, browser and parity jobs with private profiles, ports and output |
| Compiler and editors · `analyzers`, `compiler`, `language-server`, `ide-clients`, `font-tools` | Diagnostic, generator, protocol and utility cases | Isolate model builds, editor bundles and generated consumers |
| Distribution · `app-build`, `cli`, `templates`, `packaging`, `package-metadata`, `native-packages`, `native-packages-three` | Argument parsing, templates and metadata | Private restore, pack, feed, consumer, publish and variant checks |
| Samples · `samples-desktop`, `samples-m2c`, `samples-m10`, `samples-m6b`, `samples-m6b-crate`, `samples-web` | Select individual app, shared fixture or crate | Expand by target and configuration, split publishing from timed verification |
| Test ownership · `tests-ravia`, `tests-portable`, `tests-compiler`, `tests-language-server`, `tests-macos`, `tests-web`, `tests-three` | Map each changed test to its own suite and behavior | Preserve assembly isolation and exact case counts through moves |
| Fixtures · `tests-fixture-library`, `tests-external-fixtures`, `tests-clean-feed-styles` | Build exact fixture with declared inputs | Separate immutable inputs from mutable consumer directories |
| Documentation · `design-docs`, `learn-site`, `learn-snippets` | Check links, scope and compiled snippets as applicable | Reserve generated metadata and site outputs for their writers |
| Shared rules · `build-configuration`, `toolchain`, `validation-rules`, `instructions` | Explain impact, test validation tooling | Require full validation for uncertain or global inputs |

### Rules for extending the graph

1. Register the product owner, allowed dependencies, build inputs, tests and wider consumers. Prove a private edit can pass with forbidden downstream sources absent. Prove a contract edit selects consumers.
2. Use filters to isolate behavior, test projects to remove build dependencies, and processes to contain global state. Create another project only when it removes a dependency or measurements show a shorter critical path. A file name is insufficient evidence of independence.
3. Declare writes, nested builds, shared resources and timing sensitivity. Use the [Stage 1 scheduler](dx2.plan.md#15--schedule-independent-checks) for eligible jobs. Never start multiple top-level gates against a checkout. Use a machine-wide reservation or isolated executor for hardware and timed jobs across checkouts. An unknown resource policy defaults to exclusive execution.
4. Add a positive case and a deliberate fault to [verification](dx2-evidence.md). Register every new suite, report and variant. Review the dependency diagrams whenever an allowed direction changes.
