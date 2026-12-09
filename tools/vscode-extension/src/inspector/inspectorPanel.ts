import * as crypto from 'node:crypto';
import * as path from 'node:path';
import * as vscode from 'vscode';
import { DiagnosticsSourceInfo, HostToWebviewMessage, WebviewToHostMessage } from './protocol';
import { toZeroBasedPosition } from './treeHelpers';

/**
 * Full Chrome DevTools–style Live Visual Tree & Box-Model / Property Explorer Webview Panel.
 * Enforces a strict 128-bit cryptographic nonce CSP (`default-src 'none'`, zero `connect-src`) and restricts
 * `localResourceRoots` strictly to `dist/webview/`.
 */
export class InspectorPanel {
  private panel: vscode.WebviewPanel | undefined;
  private panelDisposables: vscode.Disposable[] = [];

  constructor(
    private readonly extensionUri: vscode.Uri,
    private readonly onMessage: (msg: WebviewToHostMessage) => void,
  ) {}

  get isVisible(): boolean {
    return this.panel !== undefined;
  }

  reveal(): void {
    if (this.panel) {
      this.panel.reveal(vscode.ViewColumn.Beside);
      return;
    }

    const webviewRoot = vscode.Uri.joinPath(this.extensionUri, 'dist', 'webview');
    const panel = vscode.window.createWebviewPanel(
      'raviaLiveInspector',
      'Ravia Live Inspector',
      vscode.ViewColumn.Beside,
      {
        enableScripts: true,
        retainContextWhenHidden: true,
        localResourceRoots: [webviewRoot],
      },
    );

    panel.webview.html = this.buildHtml(panel.webview, webviewRoot);
    const localDisposables: vscode.Disposable[] = [];
    panel.webview.onDidReceiveMessage((msg: WebviewToHostMessage) => this.onMessage(msg), null, localDisposables);
    panel.onDidDispose(
      () => {
        if (this.panel === panel) {
          this.panel = undefined;
        }
        while (localDisposables.length > 0) {
          localDisposables.pop()?.dispose();
        }
        if (this.panelDisposables === localDisposables) {
          this.panelDisposables = [];
        }
      },
      null,
      localDisposables,
    );

    this.panelDisposables = localDisposables;
    this.panel = panel;
  }

  postMessage(message: HostToWebviewMessage): void {
    if (!this.panel) return;
    void this.panel.webview.postMessage(message);
  }

  async openSourceLocation(source: DiagnosticsSourceInfo): Promise<void> {
    if (!source.filePath) return;
    try {
      const uri = vscode.Uri.file(path.normalize(source.filePath));
      const doc = await vscode.workspace.openTextDocument(uri);
      const pos = toZeroBasedPosition(source.line, source.column);
      const position = new vscode.Position(pos.line, pos.character);
      const editor = await vscode.window.showTextDocument(doc, {
        viewColumn: vscode.ViewColumn.One,
        preserveFocus: false,
      });
      editor.selection = new vscode.Selection(position, position);
      editor.revealRange(new vscode.Range(position, position), vscode.TextEditorRevealType.InCenter);
    } catch (err) {
      vscode.window.showWarningMessage(
        `Ravia Inspector: Could not open '${source.filePath}:${source.line}': ${(err as Error).message}`,
      );
    }
  }

  dispose(): void {
    this.panel?.dispose();
    this.panel = undefined;
    while (this.panelDisposables.length > 0) {
      this.panelDisposables.pop()?.dispose();
    }
  }

  private buildHtml(webview: vscode.Webview, webviewRoot: vscode.Uri): string {
    const nonce = crypto.randomBytes(16).toString('base64');
    const scriptUri = webview.asWebviewUri(vscode.Uri.joinPath(webviewRoot, 'inspector.js'));
    const styleUri = webview.asWebviewUri(vscode.Uri.joinPath(webviewRoot, 'inspector.css'));
    const csp = [
      "default-src 'none'",
      `img-src ${webview.cspSource}`,
      `style-src ${webview.cspSource} 'nonce-${nonce}'`,
      `script-src 'nonce-${nonce}'`,
    ].join('; ');

    return `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta http-equiv="Content-Security-Policy" content="${csp}" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <link rel="stylesheet" href="${styleUri}" nonce="${nonce}" />
  <title>Ravia Live Inspector</title>
</head>
<body>
  <div id="app"></div>
  <script nonce="${nonce}" src="${scriptUri}"></script>
</body>
</html>`;
  }
}
