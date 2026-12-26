---
title: Deploying to Production Web
description: Scaffold a WebAssembly head with dotnet new ravia --web or ravia add web|webgpu, iterate with ravia run -t web --watch, package trimmed Brotli/PWA bundles with ravia package web, and verify with Playwright Chromium E2E.
---

Ravia UI's Web workflow follows the same zero-Node.js, zero-`Platforms/` Continuous Native Generation (CNG) philosophy as Desktop, iOS, and Android: your shared `App.cs` and `.ravia` components stay 100% portable, while a thin companion `<App>.Web` WebAssembly project handles browser packaging and deployment.

## 1. Prerequisites

Install the .NET 11 `wasm-tools` workload once per machine, with [`ravia setup --target web`](/fundamentals/set-up-your-computer/) or by hand:

```bash
dotnet workload install wasm-tools
```

> Default `dotnet new ravia` projects remain `wasm-tools`-free so Desktop/iOS/Android developers never pay WebAssembly workload setup costs unless they opt in.

## 2. Scaffolding or Adding a Web Target

### New project (`dotnet new ravia --web`)

```bash
# Single-project app + companion Semantic HTML Web head (default renderer: html)
dotnet new ravia -n MyApp --web

# Choose renderer explicitly: html | webgpu | both
dotnet new ravia -n MyStudio --web --web-renderer webgpu
dotnet new ravia -n MyDualApp --web --web-renderer both

# Split shared-library layout + Web head
dotnet new ravia -n MyApp --split --web --web-renderer html
```

### Adding Web to an existing Ravia workspace (`ravia add`)

```bash
# Add a companion Semantic HTML (<App>.Web) project
ravia add web

# Add or upgrade to WebGPU (<App>.Web with Ravia.WebGpu + automatic HTML fallback)
ravia add webgpu

# Optional zero-bloat Web media & map adapters (auto-wired into <App>.Web when present)
ravia add video
ravia add maplibre
ravia add audio
ravia add camera
```

Ravia's CNG task (`RaviaWebEntrypointGenerator`) automatically synthesizes `Program.g.cs` and fixed-namespace `Ravia.Web.Generated.RaviaWebExports` from your existing `App.Configure(RaviaAppBuilder)` — zero hand-written WASM boilerplate.

[!code-csharp[LaneEW5aSnippets.cs](../../../../snippets/Ravia.Learn.Snippets/LaneEW5aSnippets.cs#WebCngBootstrapExample)]

## 3. Local Development (`ravia run -t web --watch`)

Run your Web head with pure-.NET `Ravia.Web.DevHost` (embedded inside the `Ravia.Web` NuGet package, zero Node.js required):

```bash
# Start live dev server, open browser, and attach Debug WebDiagnosticsRelayServer
ravia run -t web --watch

# Override renderer at runtime without editing .csproj
ravia run -t web --web-renderer webgpu --watch
ravia run -t web --web-renderer both --watch

# Or run directly via dotnet CLI (auto-opens OS browser; set RAVIA_NO_BROWSER=1 to disable)
dotnet run --project MyApp.Web/MyApp.Web.csproj
dotnet watch --project MyApp.Web/MyApp.Web.csproj
```

In `Debug` builds, `ravia run -t web` starts a loopback-pinned `WebDiagnosticsRelayServer` (`127.0.0.1` / `localhost` / `[::1]` `Origin` guard, zero argv secrets) so Rider, VS Code, and `ravia mcp` can inspect the live Web visual tree. In `Release` builds, diagnostics trim to `0 B`.

## 4. Packaging for Production (`ravia package web`)

`ravia package web` publishes a trimmed `Release` WebAssembly bundle, rewrites `<base href>`, precompresses assets with **Brotli (`.br`)** and **Gzip (`.gz`)**, emits a deterministic `ravia-web-manifest.json`, and optionally generates **PWA** (`manifest.webmanifest` + SHA-256 precache `sw.js`), **`COOP`/`COEP`** headers, and static-host configuration files:

```bash
# Standard static SPA bundle with Brotli/Gzip precompression
ravia package web --project MyApp.Web/MyApp.Web.csproj --output ./dist/web

# Sub-path deployment + PWA offline precache + COOP/COEP + Cloudflare/Netlify/Vercel/Azure/Nginx configs
ravia package web \
  --project MyApp.Web/MyApp.Web.csproj \
  --output ./dist/web \
  --base-href /my-app/ \
  --pwa \
  --pwa-name "My Ravia App" \
  --coop-coep \
  --host-preset all \
  --json
```

### Key `ravia package web` Options

| Flag | Purpose |
|---|---|
| `--web-renderer <html\|webgpu\|both>` | Override `<RaviaWebRenderer>` during `dotnet publish` |
| `--base-href <path>` | Rewrite `<base href>` (must start and end with `/`, e.g. `/app/`) |
| `--pwa` / `--pwa-name` / `--pwa-theme-color` | Generate `manifest.webmanifest` and deterministic SHA-256 precache `sw.js` |
| `--coop-coep` / `--coep <require-corp\|credentialless>` | Emit `Cross-Origin-Opener-Policy: same-origin` & `Cross-Origin-Embedder-Policy` headers (required for `WasmEnableThreads` / `SharedArrayBuffer`) |
| `--host-preset <all\|none\|cloudflare\|netlify\|vercel\|azure\|nginx>` | Generate `_headers` + `_redirects`, `vercel.json`, `staticwebapp.config.json`, or `nginx-ravia-web.conf` |
| `--no-compress` | Skip `.br` / `.gz` sidecar generation |
| `--publish-dir <dir>` | Package an already-published `wwwroot/` directory (skips `dotnet publish`) |

### Analyzing Bundle Size (`ravia analyze-size --web`)

```bash
ravia analyze-size --web MyApp.Web/MyApp.Web.csproj
# Or inspect an already-packaged dist/ folder
ravia analyze-size --web ./dist/web --json
```

## 5. Static Hosting, Caching & Security Headers

Every generated host preset enforces three production rules automatically:

1. **Immutable Fingerprinted Caching (`_framework/*`):** Long-lived `Cache-Control: public, max-age=31536000, immutable` for hashed `.wasm`, `.js`, and runtime payloads.
2. **Revalidated Entrypoints (`index.html`, `sw.js`, `manifest.webmanifest`):** `Cache-Control: no-cache` so deployments propagate immediately without stale service worker traps.
3. **SPA History Fallback (`/* -> /index.html 200`):** Deep links such as `/notes/1` or `/settings` return HTTP `200` `index.html` while missing static assets under `/_framework/*` or `/_content/*` return genuine `404` responses.

| Host | Generated Config File(s) | Notes |
|---|---|---|
| **Cloudflare Pages / Netlify** | `_headers`, `_redirects` | Serves `.br` / `.gz` automatically; `_headers` applies `/*` + per-path rules cumulatively |
| **Vercel** | `vercel.json` | Configures SPA rewrites plus `COOP`/`COEP` & `Cache-Control` headers |
| **Azure Static Web Apps** | `staticwebapp.config.json` | Configures `navigationFallback` excluding `/_framework/*` and `/_content/*` |
| **Nginx** | `nginx-ravia-web.conf` | Enables `gzip_static` / `brotli_static`, `application/wasm` MIME type, and `try_files $uri /index.html` |

## 6. Automated Browser E2E & CI Verification

Generated `wwwroot/main.js` stamps deterministic DOM readiness attributes immediately after `await runMain()` completes so Playwright tests never race async WebGPU initialization:

- `document.documentElement.dataset.raviaRenderer` (`"html"`, `"webgpu"`, or `"both"`)
- `document.documentElement.dataset.raviaWebgpuReady` (`"1"` or `"0"`)

```bash
# Run Ravia's live Chromium E2E suite (9-tab showcase + packaged --web --web-renderer both bundle)
make verify-web

# Run a single suite during iteration (set RAVIA_WEB_E2E_HEADED=1 to watch live in Chromium)
make verify-web SUITE=showcase
make verify-web SUITE=packaged

# Run side-by-side HTML <-> WebGPU layout & rendering parity checks
make verify-web-parity

# Pack all 37 NuGet packages (including Ravia.Web*, Ravia.WebGpu, and opt-in .Web adapters)
# and validate isolated local-feed builds with zero RaviaRepoRoot
make pack
make verify-nuget
```
