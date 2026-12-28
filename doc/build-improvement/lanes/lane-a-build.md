# DX2 A · Build and native boundaries

[Schedule](README.md) · [Implementation](../dx2.plan.md) · [Checklist](../milestones/dx2.md)

**Wave assignments.** W0 inputs → W1 rebuild tracking → W2 geometry → W3 frame → W4 layout and engine probe → W5 images → W6 renderers → W7 native proof.

Own compilation inputs, configurations, target isolation and the native dependency graph. Preserve the [cleanup contract](../rust-cleanup.md).

1. Confirm which DX1.3 build and coverage changes landed. Record omissions. Maintain separate kept builds and disposable gates.
2. For 1.5–1.6 declare compatible build keys and exclusive paths. Supply build keys and native staging checks to B and C for the sample pilot. Preserve static links, timing retries and cleanup.
3. Before native extraction, inventory desktop, Three, iOS and Android inputs. Test addition, modification, removal, feature changes and missing output with stable timestamps.
4. Extract geometry, frame and solver in order. Own the 2.4 consumer with fixture guidance from C. Supply B with declared package edges and D with actual emitted packages and ABI checks. Map Rendering Contracts separately from implementations. Preserve one native library.
5. After shared W5 preparation, extract Images while B extracts Text. If B cannot take typography, handle it after Images. In W6 separate paint and rendering. Keep SVG font mirroring and raw Three handle resolution in the façade. Check software exclusion against the extracted crate. Verify platform capability boundaries with fakes and target-specific adapters. Audit linkage and feature-specific coverage after each change. Prove a software test cannot compile the GPU by accident.
6. Verify the Android source graph separately from compatibility package assets.

Hand off compiler traces, output identity, static/dynamic link results, cold and warm timings, cleanup and precise rollback. Record results in [DX2 evidence](../dx2-evidence.md).
