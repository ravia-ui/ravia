---
title: Canvas, Gestures, Drag-and-Drop, Cursors & Shortcuts
description: Zero-GC 2D vector <Canvas>, pinch/pan/double-tap/long-press gestures, typed <Draggable>/<DropTarget>, desktop cursor-* utilities, and <ShortcutScope>.
---

Ravia UI ships a complete interactive studio and productivity foundation with **0 B steady-state GC** and **0.0% idle CPU**:

## 2D `<Canvas>` Vector Primitive

`<Canvas OnPaint="PaintMethod">` paints crisp anti-aliased 2D geometry straight into the unmanaged ping-pong `FrameArena` (`CanvasDrawContext` `ref struct`) and renders identically on live surfaces and `RaviaOffscreenRenderer`:

- `DrawRect`, `DrawOval`, `DrawCircle` (with optional fill + border stroke)
- `DrawLine`, `DrawDashedLine`, `DrawDashedRect` (with optional contrast halo)
- `DrawPolyline` (round/butt caps & joins with translucent join deduplication)
- `DrawImageRect` (sub-rect sprite/atlas blitting)
- `PushClipRect` and `PushClipRoundedRect` (up to 4-deep nested rounded clips, supporting rotated `<Canvas>` subtrees)
- Optional `.ravia` HUD overlay children directly inside `<Canvas>`

For handwritten C# controls, prefer the guarded [`FrameBuilder.Canvas`](/components/custom-controls-and-migration/#5-scoped-2d-vector-drawing-canvasscope--canvasbudget) (`CanvasScope` + `CanvasBudget`) helper over raw `BeginCanvas`/`CommitCanvasCommands`/`EndCanvas`.

```csharp
using Ravia;

public static void Paint(ref CanvasDrawContext ctx, float width, float height)
{
    ctx.PushClipRoundedRect(8f, 8f, width - 16f, height - 16f, 12f);
    ctx.DrawDashedRect(24f, 24f, 160f, 96f, 10f, 2f, 8f, 4f, 0f,
        ColorToken.FromTheme(ThemeColorId.Accent),
        ColorToken.FromHexRgba(0x00000080u));
    ctx.PopClip();
}
```

## Multi-Touch Pinch, Pan, Double-Tap & Long-Press

Any built-in primitive or `<Canvas>` can bind `OnPinchStart`/`OnPinchUpdate`/`OnPinchEnd`, `OnPanStart`/`OnPanUpdate`/`OnPanEnd`, `OnDoubleTap`, `OnLongPress`, and `GestureEager="true"`.

Ravia's unified zero-GC disambiguator resolves competing gestures deterministically across macOS trackpad, iOS, and Android:

`Pinch > EdgePan > PanEager > HorizontalPan > ScrollView > Pan`

Long-press timers arm demand-driven OS wakeups (`WaitAndPumpEvents(timeout)`, `NSTimer`, `Handler.PostDelayed`) strictly while a finger/pointer is held, maintaining `0.0%` idle CPU.

## Typed In-App Drag-and-Drop (`<Draggable>` & `<DropTarget>`)

`<Draggable Payload="@item">` stages payloads unboxed in a per-host `DragPayloadChannel<T>` (zero boxing, zero delegates). By default (when `<Feedback>` is omitted), dragging automatically dims the in-place source placeholder and lifts a translucent, elevated copy of the item at its exact dimensions so the pointer stays anchored to the grabbed spot; add an optional inline `<Feedback>` child to override the drag sprite with custom content. `<DropTarget TPayload="MyItem" CanAccept="..." OnDrop="...">` receives inverse-transformed target-local coordinates (`DropEventArgs`) via `HitTester.TryGlobalToLocal`.

```razor
<Draggable Payload="@card" Class="p-3 rounded-lg bg-surface cursor-grab">
    <Text>@card.Title</Text>
    <Feedback>
        <Box Class="px-3 py-2 rounded-lg bg-accent shadow-lg">
            <Text>@card.Title</Text>
        </Box>
    </Feedback>
</Draggable>

<DropTarget TPayload="CardModel" CanAccept="CanAcceptCard" OnDrop="OnCardDropped" Class="p-4 rounded-xl border">
    <Text>Drop here</Text>
</DropTarget>
```

## Desktop Mouse Cursors (`cursor-*`)

Use compile-time validated Tailwind cursor utilities (`cursor-auto`, `cursor-default`, `cursor-pointer`, `cursor-text`, `cursor-grab`, `cursor-grabbing`, `cursor-move`, `cursor-crosshair`, `cursor-not-allowed`, `cursor-ew-resize`, `cursor-ns-resize`, `cursor-nwse-resize`, `cursor-nesw-resize`) or `StyleOverride.WithCursor(...)`. Cursor changes pack into `NodeExt` with zero Flexbox relayouts.

## `<ShortcutScope>`, `OnKeyUp` & Live Held Modifiers

Wrap any view, route, or modal in `<ShortcutScope Bindings="@_shortcuts">` to register LIFO keyboard chords (`ShortcutChord.Primary(KeyCode.Z)` resolves to `Cmd` on macOS and `Ctrl` on Windows/Linux). Inactive routes/tabs and background views beneath a modal focus trap are automatically suppressed, and `<TextInput>` retains priority unless `allowInTextInput: true` is set. Components can inspect `HeldModifiers` or subscribe to `IModifierObserver` for live modifier transitions (`Shift`/`Alt` snapping).
