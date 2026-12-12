---
title: Slivers & Core Form/Tab Controls
description: Build multi-section virtualized scroll views with collapsing headers and sticky sections alongside zero-GC Tabs, generic RadioGroup, dual-thumb RangeSlider, and adaptive Date/Time pickers.
---

Ravia UI's **Sliver Scroll** model and **Core Form & Tab Controls** (`Ravia.Controls`) deliver Flutter-grade scroll composition and form ergonomics at **0 bytes of steady-state GC allocation** and **0% idle CPU** under .NET 11 NativeAOT.

## 1. Unified Multi-Section Sliver Scroll (`<CustomScrollView>`)

`<CustomScrollView>` drives a **single `ScrollStateTable` physics slot** (wheel/trackpad momentum, Apple rubber-band overscroll, Android spline fling, `RaviaScrollController`, `PageUp`/`PageDown`, pull-to-refresh, and `OnEndReached`) across any combination of:

- **Collapsing & stretching header:** `<Header Context="m">` with `<SliverAppBar>` smoothly collapses from `HeaderExpandedHeight` to `HeaderCollapsedHeight` (or `0 pt` when `HeaderPinned="false"`) and stretches on rubber-band overscroll (`HeaderStretch="true"`).
- **Sticky section headers:** `<SliverSection Sticky="true" HeaderHeight="40">` pins `<SliverHeader>` below the collapsed app bar while scrolling through the section, pushes out cleanly when the next section arrives, and maintains **zero interactive overlap** via physical clip separation.
- **Mixed 1D & 2D virtualization:** `<SliverList<TItem>>` and `<VirtualizeGrid<TItem>>` share `VirtualizeStateTable`'s `O(log N)` Fenwick prefix-sum windowing in content space, collapsing completely off-screen sections to a single `O(1)` placeholder spacer.

```razor
@using Ravia
@using Ravia.Controls

<CustomScrollView Controller="@_scroll"
                  HeaderExpandedHeight="176"
                  HeaderCollapsedHeight="56"
                  HeaderPinned="true"
                  HeaderStretch="true"
                  Class="flex-1 bg-app">
    <Header Context="m">
        <SliverAppBar Title="Field Catalog"
                      Subtitle="1,000 list items + 2,400 grid tiles over one scroll physics slot"
                      Metrics="@m" />
    </Header>
    <ChildContent>
        <SliverSection Sticky="true" HeaderHeight="40">
            <Header>
                <SliverHeader Title="Recent Events" Badge="1,000" />
            </Header>
            <Body>
                <SliverList Items="@_events" EstimatedItemHeight="52" Gap="6" Overscan="3">
                    <ItemTemplate Context="ev">
                        <Row Class="w-full px-3 py-2 rounded-lg bg-surface border border-subtle items-center justify-between">
                            <Text Class="text-sm font-semibold text-primary">@ev.Title</Text>
                            <Text Class="text-xs text-secondary">@ev.Timestamp</Text>
                        </Row>
                    </ItemTemplate>
                </SliverList>
            </Body>
        </SliverSection>

        <SliverSection Sticky="true" HeaderHeight="40">
            <Header>
                <SliverHeader Title="Asset Grid" Badge="2,400" />
            </Header>
            <Body>
                <VirtualizeGrid Items="@_tiles"
                                MinColumnWidth="148"
                                RowHeight="96"
                                RowGap="8"
                                ColumnGap="8"
                                OverscanRows="2">
                    <ItemTemplate Context="tile">
                        <Col Class="w-full h-full p-2.5 rounded-lg bg-surface border border-subtle justify-between">
                            <Text Class="text-xs font-semibold text-primary">@tile.Name</Text>
                            <Text Class="text-xs text-secondary">#@tile.Index</Text>
                        </Col>
                    </ItemTemplate>
                </VirtualizeGrid>
            </Body>
        </SliverSection>
    </ChildContent>
</CustomScrollView>
```

> **Standalone `<VirtualizeGrid<TItem>>`:** `<VirtualizeGrid>` also works directly inside a standard `<ScrollView>`. Use `Columns="3"` for a fixed grid or `MinColumnWidth="150"` for responsive column adaptation across viewport resizes.

> **Direct C# `FrameBuilder` callers:** Razor `.ravia` call sites automatically pass `forceRender: true` for `<CustomScrollView>`. Direct C# callers invoking `b.RenderChild(scrollView, id, ...)` must pass `forceRender: true` so hover/click state changes inside pinned `<Header>` or `<SliverSection>` fragments update immediately.

## 2. `Tabs`, `TabBar`, and Swipeable `TabView`

- `<Tabs>` pairs `<TabBar>` (`Underline` or `Pill` variants, optional `Scrollable="true"` horizontal strip with content-space GPU spring indicator) and `<TabView>` (`IHorizontalPanHandler` swipe with 1:1 live indicator tracking, RTL mirroring, and nested vertical-scroll arbitration).
- Inactive tab slides stay mounted under `StyleFlags.DisplayNone` at rest (all tabs when `Items.Count <= 8`; a 3-slide window when `> 8`), preserving inner form/scroll state at `0 B` GC while excluding hidden tabs from `Tab` focus and hit testing.
- Use `TabTemplate` (`RenderFragment<TabItem>`) for page bodies, `PageTemplate` (`RenderFragment<int>`) for index-based bodies, and `HeaderTemplate` (`RenderFragment<TabItem>`) for custom tab chips.

## 3. Generic `<RadioGroup<TValue>>` & `<RadioButton<TValue>>`

`RadioGroup<TValue>` and `RadioButton<TValue>` are unconstrained generics supporting C# `enum`s, primitives, `string`, `record`, and custom value types with full keyboard (`Up`/`Down`/`Left`/`Right`/`Home`/`End`, RTL-mirrored in Horizontal orientation) and disabled-item skipping.

```razor
<RadioGroup @bind-Value="_tier" Orientation="Orientation.Horizontal" AriaLabel="Plan tier">
    <RadioButton Value="@PlanTier.Starter" Label="Starter" />
    <RadioButton Value="@PlanTier.Pro" Label="Pro" />
    <RadioButton Value="@PlanTier.Enterprise" Label="Enterprise" Disabled="true" />
</RadioGroup>
```

### Important `.ravia` Generic Rules

1. **Always use `@` expressions for non-string `Value` attributes:** Write `<RadioButton Value="@PlanTier.Starter" />` rather than `Value="PlanTier.Starter"`, because `Ravia.Compiler` treats bare attribute strings on generic `TValue` parameters as `string` literals.
2. **Zero-boxing value types:** `RadioGroup<TValue>` compares values with `EqualityComparer<TValue>.Default`, which is 100% zero-boxing in .NET 11 NativeAOT for `enum`s, primitives, `string`, reference types, and `record struct` / `struct : IEquatable<T>`. Avoid plain `struct`s *without* `IEquatable<T>`, which fall back to `ValueType.Equals(object?)` and allocate a boxed copy.

## 4. Dual-Thumb `<RangeSlider>`

`<RangeSlider>` renders a single focusable `AccessibilityRole.Slider` track with two visual-only GPU-translated circular thumbs and a `TranslateX` + `ScaleX` active fill bar (`0` Taffy relayouts during drag, `0` interactive overlap, exact RTL mirroring):

- Enforces `MinSpan` separation (`End - Start >= MinSpan`).
- When `Start == End` (`MinSpan == 0`), defers thumb locking on `PointerDown` until the first non-zero `PointerMove` delta so dragging either left or right never deadlocks.
- Press `Space` or `Enter` while focused to toggle the active thumb between `Start` and `End`; step with arrows, `Shift+Arrow` (`10×`), `PageUp`/`PageDown`, `Home`, and `End`.

## 5. Adaptive `TimePicker`, `DateTimePicker` & `DateRangePicker`

All three pickers share a reusable zero-GC `TimeSelector` and range-enabled `Calendar`:

- **Desktop & Tablet (`Medium` / `Expanded`):** Open an anchored `OverlayPortal` popover whose child subtree stays mounted under `StyleFlags.DisplayNone` after first open (`0 B` GC across repeated open → step/select → close → re-open cycles).
- **Phone (`Compact`):** Present a native modal bottom sheet via cascaded `IOverlayService.ShowSheetAsync`.
- **`TimeSelector`:** Supports 24-hour and 12-hour (`00:xx` → `12:xx AM`, `12:xx` → `12:xx PM`) modes, `MinTime`/`MaxTime` clamping, and non-multiple `MinuteStep` up/down snapping with hour carry/borrow.
- **`DateRangePicker`:** Inclusive `DateRange.DaysCount` (`End - Start + 1`), two-click range selection with automatic reverse-click swap, `MaxSpanDays` out-of-span date disabling after Click 1, and `Escape`/outside-click reset of pending selection.
