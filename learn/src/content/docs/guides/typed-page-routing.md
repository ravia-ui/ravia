---
title: "Compile-Time @page Typed Router"
description: "Declarative @page routes, [SupplyParameterFromQuery], [RouteOptions], strongly-typed Routes.* URL builders, zero-reflection GeneratedRouteModule / UseGeneratedRoutes(), RAV061 compile-time validation, and full LSP support."
---

Ravia UI compiles **`@page` directives** directly into a zero-reflection, NativeAOT-compatible **`GeneratedRouteModule`** and strongly-typed **`Routes.*`** navigation URL builders—with **0 B steady-state GC**, **zero value-type boxing**, **Hot Reload–safe named factories**, and compile-time **`RAV061`** validation.

## Declaring `@page` Components

Annotate any concrete, non-generic `.ravia` component with one or more `@page` directives, typed route constraints, `[SupplyParameterFromQuery]` properties, and optional `[RouteOptions]` metadata:

```razor
@page "/notes/{NoteId:int}"
@page "/notes/{NoteId:int}/revisions/{RevisionId:guid}"
@attribute [RouteOptions(ParentPath = "/notes", BranchId = "notes")]
@inject IAppInfoService AppInfo

<Col Class="flex-1 p-6 gap-3">
    <Text Class="text-xl font-bold text-primary">@($"Note #{NoteId} ({(ViewMode == NoteViewMode.Edit ? "Edit" : "Preview")})")</Text>
    <Text Class="text-sm text-secondary">@($"Tag: {Tag ?? "none"} | Highlight: {(Highlight ? "true" : "false")}")</Text>
    <Button Class="px-3 py-2 rounded-lg bg-surface-elevated" OnClick="OnBack">
        <Text>Back</Text>
    </Button>
</Col>

@code {
    [CascadingParameter] public INavigator? Navigator { get; set; }

    [Parameter] public int NoteId { get; set; }
    [Parameter] public Guid? RevisionId { get; set; }

    [Parameter, SupplyParameterFromQuery] public string? Tag { get; set; }
    [Parameter, SupplyParameterFromQuery(Name = "mode")] public NoteViewMode ViewMode { get; set; } = NoteViewMode.Preview;
    [Parameter, SupplyParameterFromQuery] public bool Highlight { get; set; }

    private void OnBack() => Navigator?.NavigateBack();
}
```

### Supported Route & Query Parameter Types

All parameter binding unwraps `Nullable<T>` (`int?`, `Guid?`, `bool?`, `MyEnum?`, `MySpanParsable?`) with zero boxing and zero reflection:

| Type Category | Constraint Name(s) | Parsing Strategy |
|---|---|---|
| `string` | `string` (or omitted) | Direct URL-decoded string |
| `bool` / `bool?` | `bool` | `bool.TryParse(ReadOnlySpan<char>, out bool)` |
| `enum` / `TEnum?` | Enum type name | `Enum.TryParse<TEnum>(..., ignoreCase: true)` + `Enum.IsDefined<TEnum>` (skipped for `[Flags]`) |
| Built-in numeric, `Guid`, dates/times | `int`, `long`, `short`, `byte`, `uint`, `ulong`, `decimal`, `double`, `float`, `guid`, `datetime`, `datetimeoffset`, `dateonly`, `timeonly` | Constrained `ISpanParsable<T>.TryParse(..., InvariantCulture)` |
| Custom `ISpanParsable<T>` | Custom type name | Constrained `ISpanParsable<T>.TryParse(..., InvariantCulture)` |

Malformed runtime deep-link values gracefully leave the bound property at its default/initializer (`0 B` GC, never throwing an unhandled `FormatException` inside `NavHost.Render`). Declare a nullable `[Parameter]` (such as `int?` or `Guid?`) when a page needs to distinguish missing or invalid deep-link parameters explicitly.

> **Template rules:** `@page` templates must begin with `/`, omit trailing slashes on non-root paths (`/notes`, not `/notes/`), and avoid optional (`{Id?}`) or catch-all (`{*slug}`) segments—use multiple `@page` directives or `[SupplyParameterFromQuery]` instead.

## Registering Generated Routes (`UseGeneratedRoutes`)

Register all compiled `@page` routes in one line with zero reflection:

```csharp
RouteRegistry routes = new RouteRegistry()
    .UseGeneratedRoutes();
```

`GeneratedRouteRegistryExtensions.UseGeneratedRoutes()` is generated `internal` to each assembly (preventing `CS0121` collisions) and automatically chains every referenced assembly's public `GeneratedRouteModule.Instance` (discovered via `[assembly: AssemblyMetadata("Ravia.RouteModule", ...)]`) before registering local routes.

Constructor DI (`[RaviaActivator]` / `RaviaServiceLookup`) and `@inject` / `[Inject]` properties work seamlessly on `@page` components. `[RaviaScoped]` is rejected on `@page` root classes (`RAV061`) because `NavHost` does not open a per-route child DI scope—place `[RaviaScoped]` on a child component inside the page instead.

## Strongly-Typed `Routes.*` Navigation Builders

Every `@page` directive generates a strongly-typed method on `static partial class Routes` (in `RaviaRoutesNamespace`, defaulting to `RootNamespace`):

```csharp
// Parameterless static route returns an interned string literal (0 B GC)
string indexUrl = Routes.NotesIndexPage(); // "/notes"

// URI-escaped, InvariantCulture, ISO-8601 "O", lowercase bool, nullable optional query params
string detailUrl = Routes.NoteInspectorPage(
    noteId: 42,
    tag: "c# & aot",
    viewMode: NoteViewMode.Edit,
    highlight: true);
// -> "/notes/42?tag=c%23%20%26%20aot&mode=Edit&highlight=true"

navigator.Push(detailUrl);
```

- All `[SupplyParameterFromQuery]` arguments are emitted as nullable optional parameters (`T? param = null`) and omitted from the URL when `null`, preserving component default initializers.
- Required `string` path arguments guard against empty strings with `ArgumentException.ThrowIfNullOrEmpty`.
- Configure the namespace via `<RaviaRoutesNamespace>MyApp.Routing</RaviaRoutesNamespace>`.

## Compile-Time `RAV061` Diagnostics & Analyzer

`Ravia.Compiler` reports `RAV061` at build time for:

- Malformed `@page` templates, trailing slashes, `{Param?}`, `{*slug}`, unknown constraints, missing or `init`-only `[Parameter]` properties, `[RaviaScoped]` pages, cross-property case-insensitive path/query key collisions, structural duplicates (`/notes/{Id:int}` vs `/notes/{Slug}`), dead `ParentPath` targets, and `ParentPath` cycles.
- Hardcoded navigation string literals passed to `INavigator` / `NavigationController` (`Push`, `PushAsync`, `Replace`, `ResetTo`, `TryReplaceAsync`), `ShellNavigationController.NavigateDeepLinkAsync`, `new NavigationController(registry, initialPath)`, and `new ShellBranch(id, initialPath)` that do not match any `@page`, referenced `AssemblyMetadata("Ravia.Route")`, or local `RouteRegistry.Map(...)` route (or violate typed/enum constraints)—complete with `"did you mean '...'"` quick-fix suggestions!

Route literal validation defaults to enabled in app/library projects and `false` in test projects (`IsTestProject == 'true'`); override explicitly via `<RaviaValidateRouteLiterals>true</RaviaValidateRouteLiterals>` (or `false`).

## IDE & Language Server (`Ravia.LanguageServer`)

In VS Code and JetBrains Rider, `Ravia.LanguageServer` provides:

- Directive completion for `@page`, route parameter `{Param` completion from `[Parameter]` properties, `:constraint` completion (built-ins + accessible enums), and live `Routes.*` completion (including self-calling `Routes.<Self>(...)` while editing unsaved tabs).
- Rich `@page` hover documentation showing the normalized `RouteRegistry` pattern, constraint details, and bound property signature, plus case-insensitive Go-to-Definition from `{param}` to `[Parameter]` properties.
- Live cross-tab `RAV061` diagnostics and one-click `"did you mean '...'"` quick fixes.
