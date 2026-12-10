---
title: "Form, Picker, Media & Validation Controls"
description: "Zero-GC standard form inputs (Switch, Checkbox, Slider, NumericField, SegmentedControl), feedback indicators (ProgressBar, Spinner), adaptive pickers (Select, Calendar, DatePicker), swipeable media views (PagerView, Carousel), and NativeAOT-safe Form/ValidationMessage in Ravia.Controls."
---

`Ravia.Controls` provides a complete suite of desktop- and mobile-ready form, picker, feedback, media, and validation controls built strictly on Ravia's single-pass GPU primitives—preserving **0 B steady-state GC**, **0 `taffy` relayouts** during drags/springs/loops, **0.0% idle CPU**, and **zero reflection under NativeAOT**.

## Example

[!code-razor[M4b2bControlsExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/M4b2bControlsExample.ravia)]

## Typed Literal Attributes in `.ravia`

`Ravia.Compiler` and `Ravia.LanguageServer` automatically lower bare literal attribute values on custom `[Parameter]` properties of type `bool`, `int`, `long`, `float`, `double`, `decimal`, `Nullable<T>`, and `enum` (e.g., `Min="0" Max="100" Step="5" Loop="true" Presentation="Auto"`), eliminating verbose `@(...)` escapes in markup with zero runtime overhead.

## Form Inputs & Feedback

- **`<Switch>` & `<Checkbox>`:** GPU-translated spring toggle thumb (`AccessibilityRole.Switch`) and tri-state checkbox (`Value` + `Indeterminate`, `AccessibilityRole.CheckBox`) with SDF tap-ripples, keyboard `Space`/`Enter` toggling, and `InputModality`-aware touch targets (`>= 44 pt`).
- **`<Slider>`:** Continuous or stepped `double` range control (`Min`, `Max`, `Step`, `ShowValueLabel`, `ValueFormat`, `ValueChanged`, `ValueCommitted`) with `0`-relayout GPU fill/thumb transforms, `PointerCapture` dragging, and `Left`/`Right`/`Up`/`Down`/`PageUp`/`PageDown`/`Home`/`End` keyboard support (`AccessibilityRole.Slider`). Use `ValueChanged` for live 120 Hz previews and `ValueCommitted` (fired once on `PointerUp` after a click/drag change or on `KeyDown` step, never on `PointerMove`/`PointerCancel`) for persisted database or undo commits.
- **`<NumericField>`:** Stepped `double` input (`AccessibilityRole.SpinButton`) with optional `-`/`+` buttons, `Prefix`/`Suffix`, `Up`/`Down` (+ `Shift` 10×) keyboard stepping, zero-GC Frame-1 UTF-8 text synchronization, and automatic revert on invalid blur.
- **`<SegmentedControl>`:** Sliding GPU-translated spring pill (`AccessibilityRole.TabList` / `AccessibilityRole.Tab`) with `@bind-SelectedIndex` and `@bind-SelectedValue`, disabled-item skipping, and `Left`/`Right`/`Home`/`End` keyboard navigation.
- **`<ProgressBar>` & `<Spinner>`:** Determinate (`ScaleX`) and indeterminate (`UseLoopPhase`) progress bars (`AccessibilityRole.ProgressBar`) plus a single-path GPU-rotated 270° SVG arc `<Spinner>` that prunes its animation loop immediately when `Active="false"` (`0.0%` idle CPU).

## Adaptive Pickers

- **`<Select>`:** Searchable single-select dropdown (`AccessibilityRole.ComboBox`) with optional sibling clear button, keyboard filtering (`Up`/`Down`/`Enter`/`Escape`), and `PickerPresentationMode.Auto` that opens an anchored popover on `Medium`/`Expanded` viewports and an adaptive modal bottom sheet (via cascaded `IOverlayService`) on `Compact`.
- **`<Calendar>` & `<DatePicker>`:** 7-column `taffy` CSS Grid month calendar (`DateOnly?`) with 12-month quick-picker, `MinDate`/`MaxDate` clamping, `FirstDayOfWeek`, leap-year and `0001`–`9999` boundary safety, full keyboard navigation (`PageUp`/`PageDown` + `Shift` for year jumps), and adaptive popover/sheet `<DatePicker>` trigger.

## Swipeable Media Views

- **`<PagerView>` & `<Carousel>`:** Virtualized horizontal pager mounting only a 3-slide window (`active-1`, `active`, `active+1`) with bidirectional `IHorizontalPanHandler` gesture disambiguation (vertical drags scroll enclosing `<ScrollView>`, leading-edge drags defer to Cupertino swipe-back, child `<Slider>`/`<TextInput>` captures are never stolen), spring velocity flick handoff, horizontal wheel, keyboard `Left`/`Right`/`Home`/`End`, and `<Carousel>` indicator dots + `InputModality`-aware prev/next chevrons.

## NativeAOT-Safe Forms & Validation

- **`FormContext`, `<Form>`, `<ValidationMessage>`:** Explicit, reflection-free `RaviaObservable` validation store (`SetValidator`, `SetFieldValidator`, `SetError`, `MarkDirty`, `MarkTouched`, `TryValidate`, `RequestSubmit`, `Reset`). `<Form>` cascades `FormContext` and coordinates `OnValidSubmit`/`OnInvalidSubmit`; `<ValidationMessage Field="..." />` emits `0` nodes when valid and `AccessibilityRole.Status` when invalid.

## Next Steps

- [Navigation, Shells & Adaptive Overlays](/components/controls/navigation-and-overlays/)
- [On-demand accessibility](/fundamentals/accessibility/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
