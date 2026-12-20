# H-x64 — Linux x64

[Shared H contract and coverage](lane-h-linux-host.md) · [Other machine](lane-h-arm64-linux.md) · [M9 handoff](../milestones/m9.md#3-order-and-next-step) · [Designs](../design/README.md#m9)

**Status** ⬜ Awaiting native x64 hardware and verified M9.1. No ARM64 completion prerequisite. Hardware availability alone is no test result.

## Entry and ownership

Join at the latest verified OS revision. Validate landed steps in order, implement delegated work and fix architecture-specific gaps. Preserve the ARM64 path.

- Target `linux-x64` with `x86_64-unknown-linux-gnu`. glibc Linux, .NET 11 SDK, Rust GNU toolchain, clang/lld, pkg-config, Fontconfig and D-Bus development libraries. Inventory Vulkan ICDs, optional Lavapipe, portals, compositor and X server.
- Capture OS, physical CPU, process architecture, `dotnet --info`, `rustc -vV`, toolchain, device and driver versions. Verify the app and native library architecture. Cross-builds, emulation and translated processes cannot certify this RID.
- Use an isolated checkout on branch `codex/h-x64-m9`. Record the verified M9.1 SHA and current integrated base. Recheck affected contracts if main advanced. Follow the parent’s path restrictions and [serial integration rules](README.md#4-serial-merge-gate-run-one-completed-lane-at-a-time-on-main).
- Own `src/Ravia.Native.linux-x64/`, `tests/Ravia.Host.Linux.Tests/x64/` and this report. Read common sources and parent report. Take shared paths only by recorded assignment. For a common failure supply a reproducer to the ARM64 lead and agree on a single fix. Send results back for the parent matrix.
- Keep platform contracts, root project/build files, other OS hosts and Lane F read-only. Report failures with a small contract test to the owner.

## Machine queue

Apply the full parent checklist for each row on this RID. Use the repository planning, readiness, independent review and verification workflow. Carry forward any unresolved capability as an explicit pending case.

- [ ] **H1 · Native engine** — Fontconfig fallback, Vulkan surface creation on Wayland and X11, optional Lavapipe and the no-driver CPU path.
- [ ] **H2 · Linux host** — Implement or validate both Wayland and X11. Check blocking wake, fractional DPI, clipboard and drag, IBus/Fcitx composition, compositor effects, wl_shm release and XImage presentation.
- [ ] **H3 · Native features** — Portals, D-Bus, Secret Service, AT-SPI, VA-API and WebKitGTK. Verify a native preview or its declared fallback separately on each display backend.
- [ ] **H4 · Distribution** — Doctor, desktop entry, AppImage and Flatpak, clean-feed install and NativeAOT startup. Check each display backend with hardware, available system software and forced CPU.

## Verification and handoff

Run the [same host scenarios](../design/m9/hosting.md#shared-host-conformance), [surface matrix](../design/m9/surfaces.md#evidence-per-architecture) and [package checks](../design/m9/builds.md#test-projects-and-ci). Exercise default and disabled software variants, ABI offsets, AOT, idle, memory, warmed allocations and restart after surface failure. Record the parent gates and exact commands. Use explicit plugin registration until M9c.3, then repeat with generated registration before M9d.

Record independent Wayland and X11 results, including the actual connection and session type. An X11 client on XWayland does not prove native Wayland support. Keep the missing session pending.

| Step | Base and tested SHA | Commands, logs and measurements | Remaining work |
|---|---|---|---|
| H1 | Pending | Pending | Awaiting hardware |
| H2 | Pending | Pending | Awaiting hardware |
| H3 | Pending | Pending | Awaiting hardware |
| H4 | Pending | Pending | Awaiting hardware |

## Launch prompt

```text
Take H-x64 on a native Linux x64 machine. Read AGENTS.md, doc/roadmap/progress.md, milestones M9 and M14 under doc/roadmap/milestones/, doc/roadmap/lanes/lane-h-linux-host.md and this machine queue with its linked designs.
Awaiting native x64 hardware and verified M9.1. No ARM64 completion prerequisite. Join at the latest verified OS revision. Validate landed steps in order, implement delegated work and fix architecture-specific gaps. Preserve the ARM64 path.
Check the parent integration record, verify the base and select the first applicable unfinished H step. Observe path ownership and the repository review and quality gates. Record linux-x64 evidence separately. Never certify the sibling RID or merge or push without authorization.
```
