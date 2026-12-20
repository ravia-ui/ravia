# G-x64 — Windows x64

[Shared G contract and coverage](lane-g-windows-host.md) · [Other machine](lane-g-arm64-windows.md) · [M9 handoff](../milestones/m9.md#3-order-and-next-step) · [Designs](../design/README.md#m9)

**Status** ⬜ Awaiting native x64 hardware and verified M9.1. No ARM64 completion prerequisite. Hardware availability alone is no test result.

## Entry and ownership

Join at the latest verified OS revision. Validate landed steps in order, implement delegated work and fix architecture-specific gaps. Preserve the ARM64 path.

- Target `win-x64` with `x86_64-pc-windows-msvc`. Windows 11, .NET 11 SDK, MSVC and Windows SDK for the target, Rust MSVC toolchain. Inventory Visual Studio, signing tools, WebView2, display driver, D3D12 and WARP availability.
- Capture OS, physical CPU, process architecture, `dotnet --info`, `rustc -vV`, toolchain, device and driver versions. Verify the app and native library architecture. Cross-builds, emulation and translated processes cannot certify this RID.
- Use an isolated checkout on branch `codex/g-x64-m9`. Record the verified M9.1 SHA and current integrated base. Recheck affected contracts if main advanced. Follow the parent’s path restrictions and [serial integration rules](README.md#4-serial-merge-gate-run-one-completed-lane-at-a-time-on-main).
- Own `src/Ravia.Native.win-x64/`, `tests/Ravia.Host.Windows.Tests/x64/` and this report. Read common sources and parent report. Take shared paths only by recorded assignment. For a common failure supply a reproducer to the ARM64 lead and agree on a single fix. Send results back for the parent matrix.
- Keep platform contracts, root project/build files, other OS hosts and Lane F read-only. Report failures with a small contract test to the owner.

## Machine queue

Apply the full parent checklist for each row on this RID. Use the repository planning, readiness, independent review and verification workflow. Carry forward any unresolved capability as an explicit pending case.

- [ ] **G1 · Native engine** — DirectWrite fallback and D3D12 surface creation. Exercise HDR where supported, WARP availability and the no-driver CPU path.
- [ ] **G2 · Win32 host** — HWND lifetime, blocking message pump, per-monitor DPI, file drop, keyboard, TSF/IMM32 composition and focus, system materials and GDI bitmap presentation.
- [ ] **G3 · Native features** — UI Automation, Hello and Win32 services, Media Foundation, WebView2, native view lifetime and app service overrides.
- [ ] **G4 · Distribution** — Doctor, MSIX/Velopack, clean-feed install and NativeAOT startup. Check offline CPU mode, remote sessions and terminal failure handling.
- [ ] **G5 · Developer tools** — Visual Studio extension, diagnostics, Learn snippets and deployment guide. Verify installation and editing on the available IDE. Record unsupported configurations.

## Verification and handoff

Run the [same host scenarios](../design/m9/hosting.md#shared-host-conformance), [surface matrix](../design/m9/surfaces.md#evidence-per-architecture) and [package checks](../design/m9/builds.md#test-projects-and-ci). Exercise default and disabled software variants, ABI offsets, AOT, idle, memory, warmed allocations and restart after surface failure. Record the parent gates and exact commands. Use explicit plugin registration until M9c.3, then repeat with generated registration before M9d.

| Step | Base and tested SHA | Commands, logs and measurements | Remaining work |
|---|---|---|---|
| G1 | Pending | Pending | Awaiting hardware |
| G2 | Pending | Pending | Awaiting hardware |
| G3 | Pending | Pending | Awaiting hardware |
| G4 | Pending | Pending | Awaiting hardware |
| G5 | Pending | Pending | Awaiting hardware |

## Launch prompt

```text
Take G-x64 on a native Windows x64 machine. Read AGENTS.md, doc/roadmap/progress.md, milestones M9 and M14 under doc/roadmap/milestones/, doc/roadmap/lanes/lane-g-windows-host.md and this machine queue with its linked designs.
Awaiting native x64 hardware and verified M9.1. No ARM64 completion prerequisite. Join at the latest verified OS revision. Validate landed steps in order, implement delegated work and fix architecture-specific gaps. Preserve the ARM64 path.
Check the parent integration record, verify the base and select the first applicable unfinished G step. Observe path ownership and the repository review and quality gates. Record win-x64 evidence separately. Never certify the sibling RID or merge or push without authorization.
```
