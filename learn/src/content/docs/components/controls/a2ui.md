---
title: "A2UI (Generative UI v1.0)"
description: "Stream AI-generated declarative UI surfaces directly onto Ravia's 120 Hz GPU pipeline using the strict A2UI v1.0 specification with 0 B steady-state GC and NativeAOT source-generated custom catalogs."
---

**`Ravia.A2Ui`** is an opt-in, pure-`net11.0`, NativeAOT-first renderer for the **A2UI v1.0** generative UI specification. AI agents stream declarative JSON envelopes (`createSurface`, `updateComponents`, `updateDataModel`, `deleteSurface`, `callRendererFunction`, and bidirectional `action` / `callAgentFunction`) into an `A2UiSession`, and `<A2UiSurface>` renders them directly onto Ravia's single-pass GPU pipeline with **0 bytes of GC allocation per steady-state frame**, **zero WebView**, and **zero runtime reflection**.

## Architecture Highlights

- **Zero-Reflection NativeAOT Protocol:** All A2UI v1.0 envelopes, RFC 6901 JSON Pointers (`~0`/`~1`), dynamic `@path` / `@call` expressions, and Basic Catalog components are decoded directly with `Utf8JsonReader` and serialized with `Utf8JsonWriter`.
- **Full Basic Catalog (18 Components):** `Row`, `Column`, `List` (vertical virtualized `BeginVirtualize` + horizontal `ScrollView`), `Card`, `Tabs`, `Modal`, `Divider`, `Text` (with pre-parsed inline Markdown `**bold**`, `*italic*`, `` `code` ``, `[label](url)` rendered via zero-GC `RichText`), `Image`, `Icon` (including custom SVG paths), `Video`, `AudioPlayer`, `Button`, `TextField` (`shortText`, `longText`, `number`, `obscured`), `CheckBox`, `ChoicePicker` (`dropdown`, `chips`, `checkbox`, single/multi-select, filterable), `Slider`, and `DateTimeInput`.
- **All 14 Basic Catalog Functions & `@checks`:** Validation (`required`, `regex`, `length`, `numeric`, `email`), formatting (`formatString`, `formatNumber`, `formatCurrency`, `formatDate`, `pluralize`), logic (`and`, `or`, `not`), and action (`openUrl`), evaluated cleanly with ReDoS-safe regex timeouts and deterministic culture-safe fallbacks under `<InvariantGlobalization>true</InvariantGlobalization>`.
- **Source-Generated Custom Catalogs:** Annotate any C# `RaviaComponent` with `[A2UiCatalogComponent]` and `[A2UiProp]` to generate reflection-free `Utf8JsonReader` prop binders, 2-way `@path` relays, and static JSON Schema manifests at build time via `Ravia.A2Ui.Generators`.
- **Thread-Safe Background Streaming:** Stream JSONL/SSE/WebSocket chunks on any background task via `A2UiSession.IngestAsync(...)`, `IngestJsonLinesAsync(...)`, or `EnqueueMessage(...)`. `<A2UiSurface>` subscribes to `A2UiSession.GetSurfaceHandle(surfaceId)` so it wakes automatically even when mounted *before* `createSurface` arrives.

## Registering a Custom Catalog Component

Because Roslyn incremental source generators run in isolation and cannot see syntax emitted by sibling generators (`.ravia` → C#), declare `[A2UiCatalogComponent]` components in hand-written C# source (or a `partial class` code-behind file alongside `.ravia` markup).

[!code-csharp[A2UiSnippets.cs](../../../../../snippets/Ravia.Learn.Snippets/A2UiSnippets.cs#CustomCatalog)]

## Creating a Session & Streaming Surfaces

`Ravia.A2Ui` is strictly transport-agnostic—connect it to A2A, AG-UI, WebSockets, SSE, or local replays by feeding UTF-8 JSON payloads into `A2UiSession` and forwarding `ClientMessageProduced` (or `<A2UiSurface OnClientMessage="HandleMsg" />`—note: bind `RaviaCallback<T>` parameters **without `@`** in `.ravia`).

[!code-csharp[A2UiSnippets.cs](../../../../../snippets/Ravia.Learn.Snippets/A2UiSnippets.cs#SessionSetup)]

## Mounting `<A2UiSurface>` in `.ravia`

```razor
@using Ravia.A2Ui

<A2UiSurface Session="@_session"
             SurfaceId="main"
             OnClientMessage="HandleClientMessage"
             Class="flex-1 w-full" />
```

## Security & Resource Guardrails

Every untrusted agent stream is protected by default:

| Policy / Guardrail | Default Behavior |
|---|---|
| **Strict v1.0 Protocol** | Rejects payloads with `version != "1.0"` (`UnsupportedVersion`) and `updateDataModel` without an explicit `"value"` property (`null` deletes object keys or splices array items). |
| **Action-Only `openUrl`** | `openUrl` is marked `RendererOnly` + `RequiresUserActivation = true`: passive expressions (`Text`, `@checks`, `@accessibility`, action `context` args) fail with `UserActivationRequired`, and agent-initiated `callRendererFunction` RPCs fail with `UnauthorizedCaller`. It executes only on physical user actions (`Button.action.functionCall`, Markdown link click). |
| **URL Allowlisting (`A2UiUrlPolicy`)** | Blocks `javascript:`, `data:`, `file:`, `ftp:`, and raw local paths by default. Allows `https:` and `http:` (configurable via `AllowHttps` / `AllowHttp` and `CustomUriFilter`) plus offline embedded `asset://<package>/<path>` registered on a new `A2UiUrlPolicy` instance via `RegisterAssetPackage(...)` (`A2UiUrlPolicy.Default` is immutable). |
| **Bounded Resource Limits (`A2UiLimits`)** | Enforces `MaxMessageBytes` (`2 MiB`), `MaxJsonDepth` (`64`), `MaxActiveSurfaces` (`32`), `MaxComponentsPerSurface` (`2,048`), `MaxDataNodesPerSurface` (`8,192` containers + scalars with free-list reclamation), `MaxRenderDepth` (`48`), `MaxTemplateItems` (`10,000`), `MaxFunctionCallDepth` (`16`), `MaxPendingMessages` (`512`), `MaxPendingBytes` (`8 MiB`), cyclic component graph detection, and `100 ms` `Regex` timeouts. |

## Optional `Ravia.A2Ui.Video` Adapter

To keep `Ravia.A2Ui` lightweight (depending only on `Ravia` + `Ravia.Controls`), Basic Catalog `Video` components render an interactive fallback card by default. Reference the optional `Ravia.A2Ui.Video` package and call `options.UseRaviaVideo()` to mount Ravia's hardware-accelerated `<Video>` control automatically after `A2UiUrlPolicy` validation.

## Next Steps

- [Video & NativeHost](/components/controls/video-and-native-host/)
- [Zero-GC authoring guide](/fundamentals/zero-gc-guide/)
- [On-demand accessibility](/fundamentals/accessibility/)
