import * as fs from 'node:fs';
import * as path from 'node:path';
import * as vscode from 'vscode';
import {
  LanguageClient,
  LanguageClientOptions,
  ServerOptions,
} from 'vscode-languageclient/node';
import { InspectorController } from './inspector/inspectorController';
import { NodeIdentity } from './inspector/protocol';
import {
  isRaviaManagedStylesheetPath,
  RAVIA_LSP_DOCUMENT_SELECTOR,
  RAVIA_LSP_WATCHER_SPECS,
} from './lspConfig';

let client: LanguageClient | undefined;
let inspectorController: InspectorController | undefined;
let outputChannel: vscode.OutputChannel | undefined;
let activeWatchers: vscode.Disposable[] = [];

export async function activate(context: vscode.ExtensionContext): Promise<void> {
  outputChannel = vscode.window.createOutputChannel('Ravia UI Language Server');
  context.subscriptions.push(outputChannel);

  // Register Live Inspector Activity Bar sidebar & commands BEFORE optional LSP startup so opening
  // the Inspector works cleanly even in workspaces without .ravia files or a built Ravia.LanguageServer.
  inspectorController = new InspectorController(context);
  context.subscriptions.push(inspectorController);
  context.subscriptions.push(
    vscode.window.registerTreeDataProvider('raviaInspectorSidebar', inspectorController.sidebarProvider),
    vscode.commands.registerCommand('ravia.openLiveInspector', (identity?: NodeIdentity) =>
      inspectorController?.openPanel(identity),
    ),
    vscode.commands.registerCommand('ravia.inspector.connect', (targetId?: string) =>
      inspectorController?.connect(targetId),
    ),
    vscode.commands.registerCommand('ravia.inspector.disconnect', () => inspectorController?.disconnect()),
    vscode.commands.registerCommand('ravia.inspector.togglePick', () => inspectorController?.togglePickMode()),
    vscode.commands.registerCommand('ravia.inspector.refreshDevices', () => inspectorController?.refreshTargets()),
    vscode.commands.registerCommand('ravia.inspector.clearOverrides', () => inspectorController?.clearAllOverrides()),
    vscode.commands.registerCommand('ravia.restartLanguageServer', async () => {
      await stopClient();
      await startClient(context, true);
      vscode.window.showInformationMessage('Ravia UI Language Server restarted.');
    }),
  );

  try {
    await startClient(context, false);
  } catch (err) {
    outputChannel?.appendLine(`[ravia-vscode] Language Server startup failed (Live Inspector remains active): ${(err as Error).message}`);
  }
}

export async function deactivate(): Promise<void> {
  const controller = inspectorController;
  inspectorController = undefined;
  if (controller) {
    await controller.disposeAsync();
  }
  await stopClient();
}

async function startClient(context: vscode.ExtensionContext, notifyIfMissing: boolean): Promise<void> {
  const lspDll = resolveLspDllPath(context);
  if (!lspDll) {
    const hasRaviaEditor = vscode.window.visibleTextEditors.some(
      (e) => e.document.languageId === 'ravia' || isRaviaManagedStylesheetPath(e.document.uri.fsPath),
    );
    if (notifyIfMissing || hasRaviaEditor) {
      vscode.window.showErrorMessage(
        'Ravia UI: Could not locate Ravia.LanguageServer.dll. Set ravia.languageServer.path or run "make build-lsp".',
      );
    }
    return;
  }

  const dotnetExe = resolveDotnetExecutable();
  const env: NodeJS.ProcessEnv = { ...process.env };
  const dotnetDir = path.dirname(dotnetExe);
  if (dotnetDir && dotnetDir !== '.' && !env.DOTNET_ROOT) {
    env.DOTNET_ROOT = dotnetDir;
  }

  outputChannel?.appendLine(`[ravia-vscode] Launching: ${dotnetExe} exec "${lspDll}"`);

  const workspaceRoot = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
  const serverOptions: ServerOptions = {
    command: dotnetExe,
    args: ['exec', lspDll],
    options: {
      cwd: workspaceRoot,
      env,
    },
  };

  const watchers = RAVIA_LSP_WATCHER_SPECS.map((spec) =>
    createFilteredWatcher(spec.glob, spec.forwardCoalescedObjImports),
  );
  activeWatchers = watchers;

  const clientOptions: LanguageClientOptions = {
    documentSelector: RAVIA_LSP_DOCUMENT_SELECTOR.map((entry) => ({ ...entry })),
    synchronize: {
      fileEvents: watchers,
    },
    outputChannel,
  };

  client = new LanguageClient(
    'raviaLanguageServer',
    'Ravia UI Language Server',
    serverOptions,
    clientOptions,
  );

  await client.start();
}

async function stopClient(): Promise<void> {
  const watchers = activeWatchers;
  activeWatchers = [];
  for (const w of watchers) {
    w.dispose();
  }

  if (!client) {
    return;
  }

  const active = client;
  client = undefined;
  await active.stop();
}

function resolveLspDllPath(context: vscode.ExtensionContext): string | undefined {
  const config = vscode.workspace.getConfiguration('ravia');
  const configuredPath = config.get<string>('languageServer.path')?.trim();
  if (configuredPath && fs.existsSync(configuredPath)) {
    return configuredPath;
  }

  const envPath = process.env.RAVIA_LSP_PATH?.trim();
  if (envPath && fs.existsSync(envPath)) {
    return envPath;
  }

  const folders = vscode.workspace.workspaceFolders ?? [];
  for (const folder of folders) {
    const base = folder.uri.fsPath;
    const devCandidates = [
      path.join(base, 'src', 'Ravia.LanguageServer', 'bin', 'Debug', 'net11.0', 'Ravia.LanguageServer.dll'),
      path.join(base, 'src', 'Ravia.LanguageServer', 'bin', 'Release', 'net11.0', 'Ravia.LanguageServer.dll'),
      path.join(base, 'src', 'Ravia.LanguageServer', 'bin', 'Release', 'net11.0', 'publish', 'Ravia.LanguageServer.dll'),
    ];
    const match = devCandidates.find((p) => fs.existsSync(p));
    if (match) {
      return match;
    }
  }

  const bundled = context.asAbsolutePath(path.join('lsp', 'Ravia.LanguageServer.dll'));
  return fs.existsSync(bundled) ? bundled : undefined;
}

function resolveDotnetExecutable(): string {
  const config = vscode.workspace.getConfiguration('ravia');
  const configured = config.get<string>('dotnetPath')?.trim();
  if (configured && fs.existsSync(configured)) {
    return configured;
  }

  const exeName = process.platform === 'win32' ? 'dotnet.exe' : 'dotnet';
  const envRoot = process.env.DOTNET_ROOT?.trim();
  if (envRoot) {
    const candidate = path.join(envRoot, exeName);
    if (fs.existsSync(candidate)) {
      return candidate;
    }
  }

  const platformCandidates =
    process.platform === 'win32'
      ? [path.join(process.env.ProgramFiles ?? 'C:\\Program Files', 'dotnet', 'dotnet.exe')]
      : ['/usr/local/share/dotnet/dotnet', '/opt/homebrew/bin/dotnet', '/usr/bin/dotnet'];

  return platformCandidates.find((p) => fs.existsSync(p)) ?? 'dotnet';
}

type BuildOutputKind = 'none' | 'obj' | 'bin';

function classifyProjectRelativeOutput(uri: vscode.Uri): BuildOutputKind {
  const fullPath = uri.fsPath;
  const folder = vscode.workspace.getWorkspaceFolder(uri);
  const stopDir = folder?.uri.fsPath;

  // Locate the nearest owning project directory (containing *.csproj) without walking past workspace root.
  let baseDir: string | undefined;
  let dir = path.dirname(fullPath);
  while (dir) {
    try {
      if (fs.existsSync(dir) && fs.readdirSync(dir).some((f) => f.toLowerCase().endsWith('.csproj'))) {
        baseDir = dir;
        break;
      }
    } catch {
      // Ignore transient FS errors during clean/restore.
    }

    if (stopDir && path.resolve(dir).toLowerCase() === path.resolve(stopDir).toLowerCase()) {
      break;
    }

    const parent = path.dirname(dir);
    if (parent === dir) {
      break;
    }

    dir = parent;
  }

  // Only treat top-level `<ProjectDir>/obj/...` and `<ProjectDir>/bin/...` as build output;
  // preserve nested source directories like `<ProjectDir>/src/bin/State.cs`.
  if (!baseDir) {
    return 'none';
  }

  const rel = path.relative(baseDir, fullPath);
  if (!rel || rel.startsWith('..') || path.isAbsolute(rel)) {
    return 'none';
  }

  const segments = rel.split(/[\\/]/);
  if (segments.length < 2) {
    return 'none';
  }

  const topDir = segments[0].toLowerCase();
  if (topDir === 'bin') return 'bin';
  if (topDir === 'obj') return 'obj';
  return 'none';
}

function createFilteredWatcher(glob: string, forwardCoalescedObjImports: boolean): vscode.FileSystemWatcher {
  const raw = vscode.workspace.createFileSystemWatcher(glob);
  const onCreate = new vscode.EventEmitter<vscode.Uri>();
  const onChange = new vscode.EventEmitter<vscode.Uri>();
  const onDelete = new vscode.EventEmitter<vscode.Uri>();
  const pendingTimers = new Map<string, NodeJS.Timeout>();

  const scheduleOrEmit = (emitter: vscode.EventEmitter<vscode.Uri>, uri: vscode.Uri, kind: string) => {
    const outputKind = classifyProjectRelativeOutput(uri);
    if (outputKind === 'bin') {
      return;
    }

    if (outputKind === 'obj') {
      if (!forwardCoalescedObjImports) {
        return;
      }

      const key = `${kind}:${uri.fsPath}`;
      const existing = pendingTimers.get(key);
      if (existing) {
        clearTimeout(existing);
      }

      const timer = setTimeout(() => {
        pendingTimers.delete(key);
        emitter.fire(uri);
      }, 250);
      pendingTimers.set(key, timer);
      return;
    }

    emitter.fire(uri);
  };

  const subs = [
    raw.onDidCreate((uri) => scheduleOrEmit(onCreate, uri, 'c')),
    raw.onDidChange((uri) => scheduleOrEmit(onChange, uri, 'm')),
    raw.onDidDelete((uri) => scheduleOrEmit(onDelete, uri, 'd')),
  ];

  return {
    ignoreCreateEvents: raw.ignoreCreateEvents,
    ignoreChangeEvents: raw.ignoreChangeEvents,
    ignoreDeleteEvents: raw.ignoreDeleteEvents,
    onDidCreate: onCreate.event,
    onDidChange: onChange.event,
    onDidDelete: onDelete.event,
    dispose: () => {
      for (const timer of pendingTimers.values()) {
        clearTimeout(timer);
      }
      pendingTimers.clear();
      subs.forEach((s) => s.dispose());
      onCreate.dispose();
      onChange.dispose();
      onDelete.dispose();
      raw.dispose();
    },
  };
}
