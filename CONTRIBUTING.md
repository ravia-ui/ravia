# Contributing to Ravia UI

Thank you for your interest in **Ravia UI**!

## External Pull Requests Policy

**Ravia UI does not accept external pull requests.** Any pull request opened by a non-maintainer account is automatically closed and locked by GitHub Actions.

Why? Ravia UI enforces strict cross-language invariants — `0` bytes of managed GC allocation per rendered frame, byte-exact C# 15 / Rust `#[repr(C)]` `FrameArena` ABI layouts, NativeAOT zero-trim compatibility, and `≥ 90%` line-coverage gates — that require tightly coordinated internal design across milestones `M0`–`M3`. Keeping code authorship internal lets the project move quickly without leaving external contributors waiting in review queues.

Because Ravia UI is licensed under [**Apache 2.0**](./LICENSE), you are always free to fork the repository for your own needs under the terms of the license.

## Internal Validation Policy

Maintainer changes follow the invariants and three-tier validation workflow defined in [`AGENTS.md`](./AGENTS.md):

- **Current mandatory full gates (`make ci` + applicable NativeAOT, packaging, Web, and docs checks) remain active until DX2 W7 V3 confirms activation and seeds `refs/ravia/verified-integration`.**
- Once activated at V3, local edits use focused feedback (`make quick`, `make test-lane`, `make test-native-layer`), tasks validate impacted routes (`make affected`, recording explicit outstanding integration work), and the Integration Coordinator runs full serial gates (`make ci` + applicable extras) on `main` against the combined delta from `refs/ravia/verified-integration` before advancing that ref atomically.

## Submitting Feature Requests

We actively welcome **Feature Requests**!

To propose a feature, control, layout capability, or platform bridge:

1. Open a [**New Feature Request**](../../issues/new?template=feature_request.yml) (blank free-form issues are disabled so every proposal captures clear context).
2. Describe the **real-world problem or UI scenario** you want to solve, the `.razor` / C# API ergonomics you envision, and which target platforms (`Windows`, `macOS`, `Linux`, `iOS`, `Android`, `Web`) matter for your use case.
