# Contributing to Ravia UI

Thank you for your interest in **Ravia UI**!

## External Pull Requests Policy

**Ravia UI does not accept external pull requests.** Any pull request opened by a non-maintainer account is automatically closed and locked by GitHub Actions.

Why? Ravia UI enforces strict cross-language invariants — `0` bytes of managed GC allocation per rendered frame, byte-exact C# 15 / Rust `#[repr(C)]` `FrameArena` ABI layouts, NativeAOT zero-trim compatibility, and `≥ 90%` line-coverage gates — that require tightly coordinated internal design across milestones `M0`–`M3`. Keeping code authorship internal lets the project move quickly without leaving external contributors waiting in review queues.

Because Ravia UI is licensed under [**Apache 2.0**](./LICENSE), you are always free to fork the repository for your own needs under the terms of the license.

## Submitting Feature Requests

We actively welcome **Feature Requests**!

To propose a feature, control, layout capability, or platform bridge:

1. Open a [**New Feature Request**](../../issues/new?template=feature_request.yml) (blank free-form issues are disabled so every proposal captures clear context).
2. Describe the **real-world problem or UI scenario** you want to solve, the `.razor` / C# API ergonomics you envision, and which target platforms (`Windows`, `macOS`, `Linux`, `iOS`, `Android`, `Web`) matter for your use case.
