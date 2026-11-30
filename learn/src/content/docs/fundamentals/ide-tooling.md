---
title: IDE Tooling (.ravia, Rider & VS Code)
description: First-class JetBrains Rider and VS Code support for Ravia UI using .ravia components, the Roslyn-backed Ravia.LanguageServer, and installable IDE packages.
---

Although Ravia UI's markup syntax is based on Razor, Ravia uses its own dedicated **`.ravia`** component extension paired with a **Roslyn-backed Language Server (`Ravia.LanguageServer`)** and installable **JetBrains Rider** and **VS Code** extensions so your IDE treats Ravia markup as a native C#/Ravia declarative UI language rather than browser HTML.

## Why `.ravia` alongside `.razor`?

Standard `.razor` files trigger built-in ASP.NET / Blazor HTML analyzers in JetBrains Rider and Visual Studio:

- HTML treats `<col>` as a void table element, causing false closing-tag errors around `<Col>` / `<Box>` layouts.
- ASP.NET Razor IntelliSense expects `Microsoft.AspNetCore.Components.ComponentBase` and HTML attributes rather than `RaviaComponent`, typed Ravia primitives, and Ravia's `UiEvent` method-group handlers.

Naming components `App.ravia` + `App.ravia.cs` bypasses the built-in HTML/Blazor parser cleanly while remaining **100% backward compatible** with `.razor`:

- `Ravia.Compiler` automatically registers both `**/*.ravia` and `**/*.razor` as Roslyn `AdditionalFiles` and nests `*.ravia.cs` under `*.ravia` in Solution Explorer.
- Generated source files use `<Name>.ravia.g.cs` (for `.ravia`) and `<Name>.razor.ravia.g.cs` (for `.razor`), preserving .NET Hot Reload safety (`ENC0080`).
- You can migrate existing files one component at a time simply by renaming `Foo.razor` → `Foo.ravia` and `Foo.razor.cs` → `Foo.ravia.cs`.

## What the Ravia Language Server provides

`src/Ravia.LanguageServer` is a .NET 11 stdio JSON-RPC LSP 3.17 server that directly reuses `Ravia.Compiler`'s parser, Tailwind validator, and Roslyn `MSBuildWorkspace`:

1. **Instant Syntax Tier (`< 5 ms`):**
   - Live **`RAV001`–`RAV021`** diagnostics with exact per-token spans (only the offending Tailwind token is underlined, not the whole `Class="..."` string).
   - 1-click **Quick-Fix** code actions for `RAV010` typos (preserving `hover:`, `focus:`, and `active:` prefixes).
   - **Tailwind utility completion** (`flex-col-reverse`, `hover:bg-accent`, etc.), **Ravia primitive completion** (`<Row>`, `<Col>`, `<Box>`, `<ScrollView>`, `<TextInput>`, ...), and **attribute completion**.
2. **Roslyn Semantic Tier (`.ravia.cs` & Project Symbols):**
   - **Go-to-Definition** (`Cmd+B` / `F12`) from `@foreach (ChatMessage msg in _messages)`, `OnInput="@HandleMessageInput"`, and `<ChildComponent />` directly into `App.ravia.cs` or `ChildComponent.ravia`.
   - **Semantic Highlighting** coloring C# types, structs, fields, methods, properties, locals, and parameters inside `.ravia` files.
   - **Live C# Completion** even on incomplete typing (`@msg.`, `OnInput="@`, `<CounterCard `) plus `[Parameter]` attribute completion for custom components.
   - **Hover Tooltips** for Tailwind tokens, Ravia primitives, and C# symbol signatures with XML `<summary>` documentation.

## Installing the JetBrains Rider Plugin

The Rider plugin (`tools/rider-plugin/`) bundles both the shared TextMate grammar (`tools/grammar/ravia.tmLanguage.json`) and a Release build of `Ravia.LanguageServer`.

### 1. Build the plugin ZIP

From the repository root:

```bash
make build-rider-plugin
```

This publishes `Ravia.LanguageServer` in Release mode and packages the installable plugin archive at:

```text
tools/rider-plugin/build/distributions/ravia-rider-plugin-0.1.0.zip
```

> On macOS, `make build-rider-plugin` automatically detects JetBrains Rider's bundled JBR runtime at `/Applications/Rider.app/Contents/jbr/Contents/Home` if `JAVA_HOME` is not set.

### 2. Install in Rider

1. Open JetBrains Rider (`2025.3` or newer).
2. Navigate to **Settings / Preferences → Plugins**.
3. Click the gear icon (**⚙️**) → **Install Plugin from Disk...**.
4. Select `tools/rider-plugin/build/distributions/ravia-rider-plugin-0.1.0.zip` and restart Rider when prompted.
5. Open any `.ravia` file (such as `samples/Ravia.Samples.M2c.Shared/App.ravia`) to activate syntax highlighting, diagnostics, completion, hover, and Go-to-Definition.

## Local Development Overrides

When iterating on `Ravia.LanguageServer` itself, the Rider plugin resolves the server binary in the following priority order:

1. **`RAVIA_LSP_PATH` environment variable** — absolute path to a custom `Ravia.LanguageServer.dll` (or executable).
2. **Workspace build** — `<projectRoot>/src/Ravia.LanguageServer/bin/{Debug|Release}/net11.0/Ravia.LanguageServer.dll`.
3. **Plugin-bundled binary** — `lsp/Ravia.LanguageServer.dll` inside the installed plugin ZIP.

## Reusing the Grammar in VS Code or Other Editors

Ravia UI ships an installable VS Code extension wrapper under `tools/vscode-extension/` that reuses the same `Ravia.LanguageServer`, `tools/grammar/ravia.tmLanguage.json` grammar, and `.ravia` markup icons.

### Build & Install in VS Code

```bash
make build-vscode-extension
code --install-extension tools/vscode-extension/ravia-ui-0.1.0.vsix
```

You can also install `tools/vscode-extension/ravia-ui-0.1.0.vsix` via **Extensions → `...` → Install from VSIX...** (works in VS Code and VS Code-compatible editors such as Cursor).

### Visual Studio (Windows) & Other LSP Clients

- **Visual Studio (Windows):** Visual Studio natively supports both **LSP** (`ILanguageClient` via `Microsoft.VisualStudio.LanguageServer.Client`) and **TextMate grammars** (`.tmLanguage.json`), so a Windows VSIX wrapper can reuse the exact same `Ravia.LanguageServer` and `tools/grammar/ravia.tmLanguage.json` without duplicating compiler logic.
- **Neovim / Helix / Zed:** Pair `tools/grammar/ravia.tmLanguage.json` with `dotnet exec path/to/Ravia.LanguageServer.dll` over stdio JSON-RPC.
