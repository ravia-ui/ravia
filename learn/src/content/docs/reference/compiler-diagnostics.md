---
title: "Compiler Diagnostics (RAV001–RAV021)"
description: "Complete reference for every build-time error emitted by Ravia.Compiler with causes and fixes."
---

`Ravia.Compiler` validates `.ravia` (and backward-compatible `.razor`) syntax, portable primitives, Tailwind tokens, and event bindings at compile time. All diagnostics default to **Error** so invalid markup or non-portable web APIs can never slip into a build.

| Code | Category | Summary | How to Fix |
|---|---|---|---|
| **`RAV001`** | `Ravia.Razor` | Raw HTML tag forbidden (`<div>`, `<span>`, `<p>`, `<input>`, `<img>`, `<table>`, etc.) | Replace with the suggested Ravia primitive (`<Box>`, `<Row>`, `<Col>`, `<Text>`, `<Button>`, `<TextInput>`, `<Image>`). |
| **`RAV002`** | `Ravia.Razor` | `IJSRuntime` / JS interop forbidden | Remove browser JS interop references—`Ravia.Gpu` has no embedded browser runtime. |
| **`RAV003`** | `Ravia.Razor` | Invalid `.ravia` / `.razor` syntax (unclosed tags, mismatched end tags, child elements inside leaf `<Image>` / `<TextInput>` / `<Br />`) | Fix tag balancing or remove children from leaf controls. |
| **`RAV004`** | `Ravia.Razor` | Unsupported attribute, dynamic `@Class` expression, missing required attribute (`Src` on `<Image>`, `Viewport` on `<GpuViewport>`, `Items` on `<Virtualize>`, `Open` on `<Popover>`), or invalid enum literal (e.g., `Fit="Stretch"`) | Use a compile-time literal `Class="..."`, supply required attributes, and use valid enum literals (`Fill`, `Cover`, `Contain`, `None`). |
| **`RAV005`** | `Ravia.Razor` | Reserved future primitive (`<Video>`, `<MapView>`, `<MapMarker>`, `<NativeHost>`) | Wait for Milestones `M3b`–`M3c` (these tags are reserved so apps don't collide with future core controls; `<GpuViewport>` shipped in `M3a`). |
| **`RAV010`** | `Ravia.Tailwind` | Unknown Tailwind utility token (includes *"Did you mean...?"* edit-distance suggestion) | Fix the typo or consult the [Tailwind Utility Reference](/styling/tailwind-tokens/). |
| **`RAV011`** | `Ravia.Tailwind` | Unsupported Tailwind variant prefix | Only `hover:`, `focus:`, and `active:` prefixes are supported. Use semantic color tokens (`bg-surface`, `text-primary`) instead of `dark:`. |
| **`RAV012`** | `Ravia.Tailwind` | Malformed arbitrary value or color (e.g., `bg-[#ZZZZZZ]`, `w-[abc]`, or `/50` opacity on a semantic theme token) | Use valid `[12px]`, `[50%]`, `[#RRGGBB]`, or apply `/0`–`/100` opacity strictly to literal colors. |
| **`RAV020`** | `Ravia.Events` | Invalid or anonymous event handler binding (e.g., `OnClick="() => _count++"`) | Bind a named method (`OnClick="Increment"` or `OnInput="HandleInput(e)"`) to stay 0-GC and Hot Reload safe. |
| **`RAV021`** | `Ravia.Assets` | Embedded image asset not found in `<RaviaAsset>` items (includes *"did you mean...?"* edit-distance suggestion) | Declare the file via `<RaviaAsset Include="assets/**" />` in your `.csproj`, fix the typo, or prefix with `file://` for an external filesystem path. |

## Examples

### `RAV001` — Raw HTML Tag
```razor
@* Bad (RAV001) *@
<div class="p-4"><span>Hello</span></div>

@* Good *@
<Col Class="p-4"><Text>Hello</Text></Col>
```

### `RAV020` — Anonymous Lambda Event Binding
```razor
@* Bad (RAV020) *@
<Button OnClick="() => _count++">+1</Button>

@* Good *@
<Button OnClick="Increment">+1</Button>
```

### `RAV021` — Missing Embedded Asset
```razor
@* Bad (RAV021 — typo or missing <RaviaAsset Include="assets/**" />) *@
<Image Src="assets/images/testimg.jpgg" Class="w-32 h-32" />

@* Good (validated at compile time against <RaviaAsset>) *@
<Image Src="assets/images/testimg.jpg" Class="w-32 h-32" />

@* Good (explicit external filesystem path) *@
<Image Src="file://photos/external.jpg" Class="w-32 h-32" />
```

## Next Steps

- [Components (`.ravia` & `.ravia.cs`)](/components/)
- [IDE Tooling (`.ravia`, Rider & VS Code)](/fundamentals/ide-tooling/)
- [Tailwind utility reference](/styling/tailwind-tokens/)
- [Live Hot Reload](/fundamentals/hot-reload/)
