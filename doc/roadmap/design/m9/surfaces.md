# Native surface ABI, presentation and recovery

[Design conventions](../README.md#m9) · [M9 checklist](../../milestones/m9.md) · [M14 startup policy](../../milestones/m14.md#startup-policy)

**Scheduled design for M9.0, M9.1A, G1–G4 and H1–H4.** A owns the shared ABI and validation. G and H own their target modules. Coordinate root Cargo changes through the integration owner.

## ABI worksheet

Start from [managed types](../../../../src/Ravia.Gpu/RaviaGpuTypes.cs), [Rust ABI](../../../../native/ravia_native/src/abi.rs) and [surface creation](../../../../native/ravia_native/src/gpu/surface.rs). Record exact numeric values in M9 §5 before merging either new provider.

| Kind | Primary slot | Secondary slot | Owner and validation |
|---|---|---|---|
| 0 None | — | — | Reject for a window surface. Keep headless creation separate. |
| 1 CoreAnimationLayer | Live CAMetalLayer pointer | Zero | Existing Apple host keeps the layer alive. |
| 2 AndroidNativeWindow | Acquired ANativeWindow pointer | Zero | Keep acquisition and release balanced through surface replacement. |
| 3 Win32, proposed | HWND | HINSTANCE | G validates window lifetime, instance and UI thread. |
| 4 Wayland, proposed | wl_surface pointer | wl_display pointer | H keeps both live on the owning connection until GPU teardown. |
| 5 X11, proposed | Xlib Window ID | Display pointer | H validates the integer XID and matching display. Never dereference the ID. |

For the current 64-bit descriptor, assert offsets in both languages for primary 0, secondary 8, kind 16, mode 20, physical width 24, height 28, DPI 32 and flags 36. Assert size 40 and alignment 8. Keep the two existing kind values and flag meanings. Reject unknown kinds, missing required handles and a kind unavailable on this build before any unsafe conversion. Test invalid inputs with a fake conversion boundary. Never pass invented nonzero pointers to a live driver.

**Decision proof.** Validate X11 visual choice and screen metadata on a real display. If a valid surface requires information the two slots cannot represent, introduce an explicitly versioned descriptor and matching entry point through A. Preserve the old call for existing consumers. Never hide extra fields in DPI, flags or padding. Test a mismatched native binary before enabling the new path.

## Where the change goes

- The current window interface exposes one handle. Add an additive provider for a typed handle snapshot with kind and both slots. Preserve the existing single-handle path for Apple and Android. Build the final descriptor using one window generation and one metrics snapshot. Exercise startup, smoke, embedding, resize and recreation. A new enum value alone cannot deliver the second handle.
- Keep shared surface policy, adapter limits, text layout, shaders and rasterization in ravia_native. Select target modules under `src/platform/` with Cargo target dependencies. The coordinator lands module declarations and buildable unsupported stubs first. G owns `windows/`, H owns `linux/` and A migrates Apple and Android behavior without changing its outputs.
- Linux compiles both X11 and Wayland paths. Bind the backend to the actual window connection. A Wayland window cannot be presented by switching its handle kind to X11. Record backend and display type with each result.
- Treat handles as borrowed for the lifetime of the surface. Keep the owner alive until all submissions, cached presentation and attached native resources are retired. Rust must never free the host's window. Test window close during async delivery.

## One window, three presentation paths

| Host | Hardware attempt | System software attempt | Built-in CPU presentation |
|---|---|---|---|
| Windows | D3D12 | WARP where available | Win32 DIB and GDI blit |
| Linux Wayland | Vulkan | Installed Lavapipe | wl_shm with compositor release tracking |
| Linux X11 | Vulkan | Installed Lavapipe | XImage with correct stride and visual |
| macOS reference | Existing Metal path | Existing availability policy | Existing Mac bitmap presenter |

Use [RaviaRendererSelector](../../../../src/Ravia.Host/RaviaRendererSelector.cs) and M14 mode rules. The table describes automatic fallback. Forced CPU must avoid GPU initialization altogether. Hardware-only requests must not silently accept a software device. Capture attempted backend, actual device type, failure status, effective capabilities and final presenter. A CPU device selected by wgpu is distinct from the built-in renderer.

For a 3840 × 2160 BGRA8 fixture one tightly packed buffer takes 33,177,600 bytes. Two take 66,355,200 bytes. Count actual stride and all live buffers against the 64 MiB presentation budget. Simulate delayed release and resize before reuse. Coalesce pending updates when no free buffer exists. Never overwrite an in-flight buffer or allocate an unbounded queue.

## Window lifetime fixture

| Event | Required observation |
|---|---|
| Open at fractional scale | Logical input and physical pixels agree at adjacent shared edges. |
| Resize to zero or minimize | Suspend presentation until valid metrics arrive. Preserve the last valid generation policy. |
| Resize while a frame is cached | Reject stale generation replay. Recreate resources for current physical dimensions. |
| Acquire timeout with active input | Preserve existing timeout handling and input isolation. Do not repeat application actions or reenter the scene. |
| Close while retry is pending | Cancel the pending wake and release the old surface before its native handles. |
| Reopen with recycled handle | No stale timer, cached frame, external texture or overlay reaches the new owner. |
| Terminal initialization failure | Emit the attempt report and use the platform reporter once. No idle retry loop. |

Carry forward [submission tests](../../../../tests/Ravia.Tests/SurfaceSubmissionTests.cs), [timeout tests](../../../../tests/Ravia.Tests/SurfaceTimeoutRecoveryTests.cs) and the [device evidence protocol](../../../../tests/SurfaceTimeoutVerification/README.md). Extend the existing controller and recovery pump. Do not invent independent timeout constants in G/H.

Use the [shared host conformance suite](hosting.md#shared-host-conformance) for these cases. Record GPU, system software and built-in CPU paths separately. A packaged CPU pass cannot substitute for GPU recovery evidence.

## Evidence per architecture

G starts on aarch64-pc-windows-msvc and H on aarch64-unknown-linux-gnu. Add x86_64-pc-windows-msvc and x86_64-unknown-linux-gnu on their respective native machines as they arrive. Keep one ABI per supported layout and repeat the same cases independently. Check default and disabled software features, package symbols, AOT startup, fallback selection, UI input, cold and warm timings, memory, 0 B managed frame paths and idle waits. Include real high-DPI transitions where available. Record unavailable drivers and untested modes explicitly. [Build and release](builds.md) defines the artifact handoff.
