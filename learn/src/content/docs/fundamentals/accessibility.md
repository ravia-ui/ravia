---
title: "On-Demand Accessibility (VoiceOver)"
description: "Expose Ravia UI's FrameArena scene graph on demand to macOS VoiceOver (NSAccessibility) with 0 B GC and 0% CPU overhead when assistive tech is inactive."
---

Ravia UI renders directly to Metal via `wgpu`, so screen readers cannot inspect raw GPU pixels unless backed by a semantic accessibility tree. Ravia projects its laid-out [`FrameArena`](/api/ravia/framearena/) into an [`AccessibilityTree`](/api/ravia/accessibilitytree/) **strictly on demand**—materializing zero accessibility objects and allocating **0 bytes** on the GC heap while VoiceOver or Accessibility Inspector is inactive.

## Authoring Accessible `.ravia` / `.razor` Components

All Ravia primitives automatically project semantic roles, focus state, clip-aware bounds, and actions:

- **`<Button>`:** Exposes `AXButton`, derives its label from child `<Text>` (suppressing duplicate child `AXStaticText`), and wires VoiceOver `VO+Space` (`accessibilityPerformPress`) directly to `OnClick`.
- **`<TextInput>`:** Exposes `AXTextField` (or `AXSecureTextField` when `IsPassword="true"`), placeholder text, live UTF-16 selection ranges, programmatic value/selection updates, and automatic password redaction (plaintext passwords are never exposed to assistive tools).
- **`<Image>`:** Wires `Alt="..."` directly to `AXImage` (`accessibilityLabel`).
- **`<ScrollView>`, `<Popover>`, `<Tooltip>`:** Propagate ancestor clip rects (omitting scrolled-offscreen nodes), layer overlays in reverse paint order, and scope VoiceOver traversal inside modal `TrapFocus="true"` popovers.
- **`AriaLabel`:** Supported on all Ravia primitives (static literal or `@expr`) to give explicit VoiceOver labels to icon buttons, inputs, images (overriding `Alt`), and regions.

[!code-razor[AccessibilityExample.razor](../../../../snippets/Ravia.Learn.Snippets/AccessibilityExample.razor)]

## Zero-GC Architecture When Inactive

1. **Zero Rust ABI Changes:** Semantic role hints (`StyleFlags.RoleButton`, `StyleFlags.RoleTextInput`, `StyleFlags.RoleScrollArea`) occupy spare bits inside `StyleFlags`, keeping `ElementNode` (`256 B`) and `Style` (`212 B`) unchanged.
2. **Pre-Allocated Metadata Table:** [`AccessibilityMetadataTable`](/api/ravia/accessibilitymetadatatable/) stores interned `AriaLabel`/`Alt` strings and reusable per-slot UTF-8 placeholder byte buffers (`0 B` GC on steady-state frames), automatically rebasing across memoized subtree copies and pruning unmounted entries.
3. **Lazy macOS Proxy Activation:** `RaviaMetalView` keeps `_a11yActive = false` until AppKit receives an actual `accessibilityChildren`, `accessibilityHitTest:`, or `accessibilityFocusedUIElement` query. Removed or disposed `RaviaAccessibilityElement` proxies mark themselves detached and post `AXUIElementDestroyed` before release so external HIServices retains remain safe.

## Testing Accessibility Without a Screen Reader

Call [`FrameLoopController.BuildAccessibilityTree()`](/api/ravia-host/frameloopcontroller/) and `PerformAccessibilityPress` / `PerformAccessibilityFocus` / `PerformAccessibilitySetValue` / `PerformAccessibilitySetSelectedTextRange` directly in xUnit tests to assert roles, labels, password redaction, scroll clipping, and modal focus traps on every CI run.

## Next Steps

- [Platform Bridge (`Ravia.Bridge`)](/fundamentals/platform-bridge/)
- [Zero-GC Authoring Guide](/fundamentals/zero-gc-guide/)
- [Events, Focus & Keyboard](/components/events-and-focus/)
