---
title: "Navigation, Shells & Adaptive Overlays"
description: "Reflection-free stack navigation (Ravia.Navigation), tablet-first AdaptiveScaffold and SplitView shells, animated dialogs and adaptive sheets, persistent multi-detent BottomSheet, Menu, and ScrollView pull-to-refresh / OnEndReached hooks."
---

`Ravia.Navigation` and `Ravia.Controls` build multi-screen, tablet-first declarative applications purely on Ravia's zero-GC GPU primitives—preserving **0 B steady-state GC**, **zero reflection under NativeAOT**, and **0.0% idle CPU**.

## Example

[!code-razor[M4b2aNavigationOverlaysExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/M4b2aNavigationOverlaysExample.ravia)]

## `Ravia.Navigation`

- **`RouteRegistry` & `IRouteModule`:** Register explicit factory delegates (`Map("/", ...)` / `Map("/items/{id}", ...)`) and compose routes from external feature libraries via `MapModule(IRouteModule)` with zero reflection. Literal segments outrank `{param}` segments, and URL-decoded query parameters merge behind path parameters.
- **Deep-link parent fallback (`RouteOptions`):** Pass `new RouteOptions(ParentPath: "/locations/{locId}", BranchId: "locations")` to `Map(...)` so deep-linking directly into a nested route (`Depth == 1`) automatically routes to its owning branch, reports `CanNavigateBack == true`, and animates `NavigateBack()` back up the logical parent hierarchy with URL-encoded `{param}` substitution. Missing `{param}` placeholders or self-cycles fail fast at `Map(...)` time with `ArgumentException`.
- **`NavigationController` & `<NavHost>`:** Cascades `INavigator` (`Push`, `PushAsync<TResult>`, `Replace`, `Pop`, `NavigateBack`, `TryPopAsync`, `TryNavigateBackAsync`, `TryReplaceAsync`, `TryPopToRootAsync`, `ResetTo`) and animates transitions strictly on GPU `VisualEffect` transforms (`0` `taffy` relayouts). On `NavigationPlatformStyle.Cupertino`, leading-edge horizontal drags (`x <= 20 pt`) scrub the transition with `AnimationPool.SetSpringVelocity` handoff without stealing left-edge taps or vertical scrolling.
- **Navigation leave guards (`ICanDeactivate` & `@implements`):** Implement `ICanDeactivate` directly in `.ravia` via `@implements ICanDeactivate` (or register descendant guards via `INavigator.RegisterLeaveGuard`). Define both the synchronous zero-GC `bool CanDeactivateNow { get; }` check (immediately blocking iOS swipe-back without allocations when dirty) and `ValueTask<bool> CanDeactivateAsync(NavigationLeaveReason reason, CancellationToken ct)` for confirmation dialogs. Multi-entry exits (`TryPopToRootAsync`, `ResetTo`, deep-link resets) inspect every leaving route in top-down order with re-entrancy (`IsLeaveGuardPending`) and staleness protection.
- **Nested shell drill-ins (`ShellNavigationController` & `<ShellNavHost>`):** Coordinate one `NavigationController` per tab branch (`ShellBranch(Id, InitialPath)`). `<ShellNavHost>` preserves inactive branch stacks under `StyleFlags.DisplayNone` + `InteractionSuppressionScope` with `<NavHost IsActive="false">` so hidden branches never hijack Back, Escape, or swipe-back. `NavigateDeepLinkAsync(path)` resolves `RouteOptions.BranchId`, enforces leave guards on leaving and replaced routes, and pushes smoothly when already on the resolved parent.
- **State preservation:** `KeepInactiveRoutesMounted = true` (default) keeps occluded lower routes mounted under `StyleFlags.DisplayNone` so `<ScrollView>` offsets and local state survive push/pop with ~0 CPU memoization.

## Adaptive Shells (`Ravia.Controls`)

- **`<AdaptiveScaffold>`:** Automatically morphs across `WindowSizeClass` (`Compact < 600 pt` Bottom Bar ↔ `Medium 600–839 pt` Navigation Rail ↔ `Expanded >= 840 pt` persistent Sidebar), supports a dedicated narrow `<RailHeader>` slot for the Medium rail, and honors `InputModality`-aware `>= 44–48 pt` touch targets via `ControlMetrics`. Bind `ShellController="@Shell"` for a `0 B` GC synchronous tab-switch fast path when clean (falling back to `TrySelectBranchAsync` when a dirty route guard is active), or bind `OnBeforeSelect` for standalone async tab confirmation.
- **`<SplitView>`:** Renders side-by-side Master + Detail/EmptyDetail panes on wide viewports and slides Detail over a `DisplayNone`-preserved Master on `Compact`, dismissing via Back, `Escape`, or left-edge swipe right.

## Animated Overlays, `<BottomSheet>`, `<Menu>` & Context Menus

- **`<OverlayHost>` & `IOverlayService`:** Cascades `ShowDialogAsync<T>`, tablet-adaptive `ShowSheetAsync<T>` (centered dialog on `Medium`/`Expanded`, spring-coupled draggable sheet on `Compact`), `ShowConfirmAsync`, `ShowContextMenuAsync(items, x, y)`, and `ShowSnackbar` (one-shot timer wake-up with `0.0%` idle CPU while static).
- **Persistent `<BottomSheet>`:** Docks via `OverlayPlacement.ViewportBottom` with `VisualEffect` vertical translation (`0` relayouts). Taps and scroll above the visible sheet pass straight through to underlying maps while the sheet body occludes pointer hits and scrolls cleanly. Set `Dismissible="@true"` with `@bind-IsVisible` to allow swipe-down-to-close past the lowest detent and a header close button.
- **`<Menu>` & Pointer-Anchored Context Menus:** Anchored `<Popover>` with `<AnimatedPresence>` scale-fade, keyboard `Up`/`Down`/`Home`/`End`/`Enter`/`Space`/`Escape` navigation, `OnSelect` (`RaviaCallback<string>`), `OnDismiss` (outside-click / Escape only), and `OnExitComplete`. Pass `AnchorX` and `AnchorY`—or call `IOverlayService.ShowContextMenuAsync(items, e.PointerX, e.PointerY)` from an `OnContextMenu` handler—to open a single depth-1 `OverlayPlacement.ViewportPoint` menu with automatic 2-axis viewport flip and clamping (injecting zero phantom flex-gap nodes).

## Leave Guards, Nested Shell, Context Menu & Autofill Example

[!code-razor[M4b3NavigationContextAutofillExample.ravia](../../../../../snippets/Ravia.Learn.Snippets/M4b3NavigationContextAutofillExample.ravia)]

## `<ScrollView>` Pull-to-Refresh & `OnEndReached`

Bind `IsRefreshing`, `OnRefresh`, `PullToRefreshThreshold` (default `64 pt`), `OnEndReached`, and `EndReachedThreshold` (default `120 pt`) directly on `<ScrollView>` for zero-GC pull-to-refresh (both Apple and Android physics profiles, including short lists) and edge-triggered infinite scrolling.

## Next Steps

- [ScrollView](/components/controls/scroll-view/)
- [Popover & Tooltip](/components/controls/overlays/)
- [Animations & transitions](/styling/animations/)
