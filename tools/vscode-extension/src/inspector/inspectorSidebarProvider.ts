import * as vscode from 'vscode';
import { DiagnosticsServerInfo, InspectorTarget, UiTreeNode, UiTreeSnapshot } from './protocol';
import { formatPrimaryTag, nodeIdentityOf, overrideKey } from './treeHelpers';

export interface SidebarSnapshot {
  connected: boolean;
  statusText: string;
  hudText: string;
  targets: InspectorTarget[];
  serverInfo: DiagnosticsServerInfo | null;
  tree: UiTreeSnapshot | null;
  activeOverrideKeys: Set<string>;
}

type SidebarItemKind = 'status' | 'action' | 'section' | 'target' | 'treeNode';

export class SidebarItem extends vscode.TreeItem {
  constructor(
    public readonly itemKind: SidebarItemKind,
    label: string,
    collapsibleState: vscode.TreeItemCollapsibleState,
    public readonly target?: InspectorTarget,
    public readonly uiNode?: UiTreeNode,
  ) {
    super(label, collapsibleState);
  }
}

/**
 * Compact Activity Bar sidebar TreeDataProvider displaying connection status, discovered Desktop/iOS/Android
 * targets (1-click attach), quick actions, and a live top-level Visual Tree preview.
 */
export class InspectorSidebarProvider implements vscode.TreeDataProvider<SidebarItem> {
  private readonly emitter = new vscode.EventEmitter<SidebarItem | undefined>();
  readonly onDidChangeTreeData = this.emitter.event;

  private snapshot: SidebarSnapshot = {
    connected: false,
    statusText: 'Disconnected',
    hudText: 'Idle',
    targets: [],
    serverInfo: null,
    tree: null,
    activeOverrideKeys: new Set(),
  };

  update(snapshot: SidebarSnapshot): void {
    this.snapshot = snapshot;
    this.emitter.fire(undefined);
  }

  dispose(): void {
    this.emitter.dispose();
  }

  getTreeItem(element: SidebarItem): vscode.TreeItem {
    return element;
  }

  getChildren(element?: SidebarItem): SidebarItem[] {
    if (!element) {
      const items: SidebarItem[] = [];

      const status = new SidebarItem(
        'status',
        this.snapshot.connected
          ? `Connected: ${this.snapshot.serverInfo?.applicationTitle ?? 'RaviaApp'}`
          : this.snapshot.statusText,
        vscode.TreeItemCollapsibleState.None,
      );
      status.description = this.snapshot.connected ? this.snapshot.hudText : 'Click a target below';
      status.iconPath = new vscode.ThemeIcon(this.snapshot.connected ? 'plug' : 'debug-disconnect');
      items.push(status);

      const openFull = new SidebarItem('action', 'Open Full Live Inspector Panel', vscode.TreeItemCollapsibleState.None);
      openFull.iconPath = new vscode.ThemeIcon('inspect');
      openFull.command = { command: 'ravia.openLiveInspector', title: 'Open Live Inspector' };
      items.push(openFull);

      if (this.snapshot.connected) {
        const pick = new SidebarItem('action', 'Toggle Tap-to-Pick Mode', vscode.TreeItemCollapsibleState.None);
        pick.iconPath = new vscode.ThemeIcon('target');
        pick.command = { command: 'ravia.inspector.togglePick', title: 'Toggle Tap-to-Pick' };
        items.push(pick);

        const disconnect = new SidebarItem('action', 'Disconnect', vscode.TreeItemCollapsibleState.None);
        disconnect.iconPath = new vscode.ThemeIcon('debug-stop');
        disconnect.command = { command: 'ravia.inspector.disconnect', title: 'Disconnect' };
        items.push(disconnect);
      }

      const targetsSection = new SidebarItem(
        'section',
        `Targets (${this.snapshot.targets.length})`,
        vscode.TreeItemCollapsibleState.Expanded,
      );
      targetsSection.iconPath = new vscode.ThemeIcon('device-mobile');
      items.push(targetsSection);

      if (this.snapshot.connected && this.snapshot.tree) {
        const treeSection = new SidebarItem(
          'section',
          `Live Visual Tree (${this.snapshot.tree.totalNodeCount} nodes)`,
          vscode.TreeItemCollapsibleState.Expanded,
        );
        treeSection.iconPath = new vscode.ThemeIcon('list-tree');
        items.push(treeSection);
      }

      return items;
    }

    if (element.itemKind === 'section' && element.label?.toString().startsWith('Targets')) {
      return this.snapshot.targets.map((t) => {
        const item = new SidebarItem('target', t.label, vscode.TreeItemCollapsibleState.None, t);
        item.description = t.detail ?? '';
        item.iconPath = new vscode.ThemeIcon(
          t.kind === 'android' || t.kind === 'ios-physical' ? 'device-mobile' : 'vm-running',
        );
        item.command = {
          command: 'ravia.inspector.connect',
          title: 'Attach to Target',
          arguments: [t.id],
        };
        return item;
      });
    }

    if (element.itemKind === 'section' && element.label?.toString().startsWith('Live Visual Tree')) {
      return (this.snapshot.tree?.roots ?? []).map((n) => this.buildUiTreeItem(n));
    }

    if (element.itemKind === 'treeNode' && element.uiNode) {
      return (element.uiNode.children ?? []).map((c) => this.buildUiTreeItem(c));
    }

    return [];
  }

  private buildUiTreeItem(node: UiTreeNode): SidebarItem {
    const hasChildren = (node.children?.length ?? 0) > 0;
    const item = new SidebarItem(
      'treeNode',
      formatPrimaryTag(node),
      hasChildren ? vscode.TreeItemCollapsibleState.Collapsed : vscode.TreeItemCollapsibleState.None,
      undefined,
      node,
    );
    const parts: string[] = [];
    if (node.testId) parts.push(`#${node.testId}`);
    if (node.text) {
      const clipped = node.text.trim().slice(0, 22);
      parts.push(`"${clipped}"`);
    }
    if (node.componentId && node.stableKey && this.snapshot.activeOverrideKeys.has(overrideKey(node.componentId, node.stableKey))) {
      parts.push('[override]');
    }
    item.description = parts.join(' ');
    item.command = {
      command: 'ravia.openLiveInspector',
      title: 'Inspect Node',
      arguments: [nodeIdentityOf(node)],
    };
    return item;
  }
}
