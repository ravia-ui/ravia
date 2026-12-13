---
title: "Declarative <Link>, <NavLink> & Universal Links"
description: "Zero-GC declarative <Link> and <NavLink> components, strongly-typed RouteTarget overloads, query-aware active matching, and 1-line UseUniversalLinks() deep-link bridging."
---

Ravia UI provides declarative **`<Link>`** and **`<NavLink>`** components, allocation-free **`RouteTarget`** navigation overloads, and 1-line **`UseUniversalLinks()`** integration in `Ravia.Navigation`—combining Blazor-style routing ergonomics with **0 B steady-state GC**, **`AccessibilityRole.Link`**, **`CursorStyle.Pointer`**, **`44 × 44 pt` touch targets**, and **`ICanDeactivate`** leave-guard safety.

## Declarative `<Link>` and `<NavLink>`

Use `<Link>` and `<NavLink>` anywhere inside a `<NavHost>` or `<ShellNavHost>` (or in persistent shell chrome by passing `Shell="@Shell"` or `Navigator="@Navigator"`). Both accept raw route paths, compile-time generated `Routes.*` strings, or explicit `RouteTarget` values:

```razor
@using Ravia.Navigation

<Row Class="flex-wrap gap-2 items-center">
    @* First-class Text + optional Icon directly inherit Class + ActiveStyle typography at 0 B GC *@
    <NavLink To="@Routes.M11a1TypedRoutesPage()"
             Text="Overview"
             Icon="@RaviaIcon.Home"
             Exact="true"
             Class="px-3 py-2 rounded-lg text-sm text-secondary"
             ActiveStyle="@s_activeNavPill"
             ActiveClass="bg-badge text-badge font-semibold"
             AriaLabel="Overview" />

    @* Query-parameterized typed route: highlights only when ?filter=aot is active *@
    <NavLink To="@Routes.M11a1TypedRoutesPage(filter: "aot")"
             Text="AOT Filter"
             Replace="true"
             Class="px-3 py-2 rounded-lg text-sm text-secondary" />

    @* Custom active-aware subtree via RenderFragment<bool> *@
    <NavLink To="@Routes.M11a1NoteInspectorPage(42)"
             Class="px-3 py-2 rounded-lg">
        <ActiveContent Context="isActive">
            <Text Class="@(isActive ? "text-sm font-semibold text-badge" : "text-sm text-primary")">
                Note #42
            </Text>
        </ActiveContent>
    </NavLink>

    @* Replace or cross-branch navigation respecting ICanDeactivate *@
    <Link To="@Routes.M11a1NoteInspectorPage(7, viewMode: M11a1NoteViewMode.Edit)"
          Text="Replace with Note #7"
          Replace="true"
          Class="px-3 py-2 rounded-lg text-sm text-primary" />
</Row>
```

### Active Styling & WCAG-AA Defaults

Define active styles with compile-time theme tokens so both Light and Dark themes preserve ≥ 4.5:1 contrast with zero runtime allocations:

```csharp
private static readonly StyleOverride s_activeNavPill = StyleOverride.None
    .WithBackground(ColorToken.FromTheme(ThemeColorId.BadgeBackground))
    .WithTextColor(ColorToken.FromTheme(ThemeColorId.BadgeText))
    .WithBorderColor(ColorToken.FromTheme(ThemeColorId.BadgeBorder))
    .WithBorderWidth(1f)
    .WithFontWeight(600);
```

- When neither `ActiveStyle` nor `ActiveContent` is supplied, `<NavLink>` applies WCAG-AA `ThemeColorId.BadgeBackground` / `BadgeText` / `BadgeBorder` defaults automatically.
- `ActiveClass` is preserved as lossless metadata for `Ravia.Web` HTML rendering (`<a href>`), while native GPU hosts use `ActiveStyle` and theme tokens at `0 B` GC.
- When `InputModality.Touch` is active, `<Link>` and `<NavLink>` clamp unset `MinWidth` and `MinHeight` to `44 pt` automatically; on desktop pointer hosts they attach `CursorStyle.Pointer` when enabled.

### Query-Aware Active Matching (`NavLinkPathMatcher`)

- **`NavLinkMatch.Prefix` (default):** Matches the exact path or any descendant on a slash segment boundary (`/notes` matches `/notes` and `/notes/42`, and rejects `/notes-archive`).
- **`Exact="true"` / `NavLinkMatch.Exact`:** Matches only the exact normalized path (`IsExact => Exact || Match == NavLinkMatch.Exact`).
- **Query sensitivity:** Any `#fragment` is stripped from both paths. When `To` omits `?query`, the active route's query string is ignored; when `To` specifies a non-empty `?query`, exact query equality is required.
- **Duplicate push protection:** `PreventDuplicatePush` defaults to `true`, making clicks on an already-active route (`Replace == false`) a `0 B` GC no-op.
- **Cross-branch shell links:** Targeting a route whose `RouteOptions.BranchId` belongs to another branch routes via `ShellNavigationController.NavigateDeepLinkAsync` (or preserves that branch's drill-in stack via `TrySelectBranchAsync` when `PreserveBranchStack="true"` and `To` targets that branch's `InitialPath`).

## Typed `RouteTarget` Overloads

`RouteTarget` is a null-safe, non-boxing `readonly struct` with implicit conversion from `string?` (stripping `#fragment` at `0 B` GC when absent):

```csharp
RouteTarget target = Routes.LaneBW4NotePage(42);
navigator.Push(target.WithTransition(NavTransitionKind.CupertinoSlide));
await navigator.TryNavigateAsync(target.WithReplace());
await shell.NavigateDeepLinkAsync(new Uri("https://app.raviaui.dev/learn-notes/42?mode=Detail"));
```

When modifiers are set on both `<Link>` and `RouteTarget`:
- `effectiveReplace = Replace || To.Replace`
- `effectiveTransition = Transition != NavTransitionKind.Auto ? Transition : To.Transition`

## 1-Line Universal Links & App Links (`UseUniversalLinks`)

Wire OS cold-launch (`IDeepLinkService.TryConsumeInitialUri`) and warm runtime deep links (`IDeepLinkService.Subscribe`) into your shell or stack controller in a single line on `RaviaAppBuilder`:

```csharp
builder.UseUniversalLinks(
    shell,
    new UniversalLinkOptions
    {
        AllowedSchemes = ["https", "myapp"],
        AllowedHosts = ["app.raviaui.dev"],
        PathPrefixToStrip = "/app",
        OnNavigated = (uri, routePath) => { /* telemetry */ },
        OnRejected = (uri, reason) => { /* log rejected URI */ },
    });
```

### Security & Normalization Guarantees (`DeepLinkRouteResolver`)

- **Raw-URI traversal rejection:** Inspects `uri.OriginalString` before `System.Uri` canonicalization plus decoded path segments, rejecting `.`, `..`, `%2e`, `%2f`, `%5c`, `\`, and NUL/control characters.
- **Safe scheme defaults:** When `AllowedSchemes` is omitted, allows `https` and valid non-reserved custom app schemes while rejecting cleartext `http` and unsafe/reserved schemes (`javascript`, `vbscript`, `data`, `file`, `blob`, `about`, `mailto`, `tel`, `sms`, `ftp`, `intent`) unless explicitly allowlisted.
- **Custom-scheme normalization:** Both `myapp://notes/42?mode=Edit` and `myapp:///notes/42?mode=Edit` normalize to `"/notes/42?mode=Edit"` (`TreatCustomSchemeHostAsFirstSegment = true` default), and `#fragment` suffixes are always stripped.
- **Leave-guard serialization:** `UniversalLinkCoordinator` runs one active navigation at a time with a latest-wins buffer for concurrent bursts; if the user clicks "Stay" on an `ICanDeactivate` prompt (`false`), any queued burst URI is dropped so the user is not re-prompted immediately.
- **Test override order safety:** `UseUniversalLinks()` defers binding past `ReplaceBridgeService<IDeepLinkService>(fake)` on both queued hosts (`RaviaTestHost`, macOS, iOS, Android) and synchronous headless hosts, and apps that do not call `UseUniversalLinks()` never materialize lazy `HostDeepLinkService`.
