# Ravia UI for Visual Studio Code

First-class VS Code support for **Ravia UI** (`.ravia`) declarative GPU components:

- TextMate syntax highlighting for `.ravia` tags, Tailwind classes, directives (`@namespace`, `@using`, `@code`), and control flow (`@foreach`, `@if`, `@switch`).
- Live `RAV001`–`RAV021` diagnostics with exact per-token spans and 1-click `RAV010` quick-fixes.
- Autocomplete for Tailwind utilities, Ravia primitives, custom `[Parameter]` attributes, and C# symbols (`@msg.`, `OnInput="@`).
- Roslyn-backed Go-to-Definition (`F12` / `Cmd+Click`), Hover with XML docs, and Semantic Highlighting into `.ravia.cs` code-behind files.

## Building & Installing Locally

From the repository root:

```bash
make build-vscode-extension
```

Install the generated `tools/vscode-extension/ravia-ui-0.1.0.vsix` via **Extensions (`Cmd+Shift+X`) → `...` → Install from VSIX...** or:

```bash
code --install-extension tools/vscode-extension/ravia-ui-0.1.0.vsix
```
