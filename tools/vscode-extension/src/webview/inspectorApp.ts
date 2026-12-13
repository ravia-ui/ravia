import {
  DiagnosticsElementInspection,
  DiagnosticsMemoMissSnapshot,
  DiagnosticsNetworkSnapshot,
  DiagnosticsProfilerFramesSnapshot,
  DiagnosticsVramBreakdown,
  HostToWebviewMessage,
  InspectorTabId,
  NodeIdentity,
  OverlayToggleState,
  StyleOverridePatch,
  WebviewToHostMessage,
} from '../inspector/protocol';
import { renderNetworkTab, renderProfilerTab, renderVramTab } from './profilerViews';
import {
  BoxEdgeKey,
  FilteredTreeNode,
  filterVisualTree,
  formatNum,
  formatPatchAsTailwind,
  formatPrimaryTag,
  identityMatches,
  nodeIdentityOf,
  overrideKey,
  withBoxEdge,
} from '../inspector/treeHelpers';

declare function acquireVsCodeApi(): { postMessage(msg: WebviewToHostMessage): void };

const vscode = acquireVsCodeApi();

interface ViewState {
  connected: boolean;
  statusText: string;
  targets: Array<{ id: string; label: string; endpointUri?: string }>;
  selectedTargetId?: string;
  tree: Extract<HostToWebviewMessage, { type: 'state' }>['tree'];
  selectedIdentity: NodeIdentity | null;
  inspection: DiagnosticsElementInspection | null;
  activeOverrideKeys: Set<string>;
  overlay: OverlayToggleState;
  themeMode: 'Dark' | 'Light';
  hudText: string;
  error: string | null;
  searchQuery: string;
  customUrl: string;
  draftPatch: StyleOverridePatch;
  activeTab: InspectorTabId;
  profilerFrames: DiagnosticsProfilerFramesSnapshot | null;
  memoMisses: DiagnosticsMemoMissSnapshot | null;
  vram: DiagnosticsVramBreakdown | null;
  network: DiagnosticsNetworkSnapshot | null;
  selectedNetworkSeq: number | null;
}

const state: ViewState = {
  connected: false,
  statusText: 'Disconnected',
  targets: [],
  tree: null,
  selectedIdentity: null,
  inspection: null,
  activeOverrideKeys: new Set(),
  overlay: { showBoxModel: true, showHud: true, showSafeAreas: false, showMemoizationFlash: false, pickMode: false },
  themeMode: 'Dark',
  hudText: 'Idle',
  error: null,
  searchQuery: '',
  customUrl: '',
  draftPatch: {},
  activeTab: 'inspector',
  profilerFrames: null,
  memoMisses: null,
  vram: null,
  network: null,
  selectedNetworkSeq: null,
};

const appRoot = document.getElementById('app')!;

function post(msg: WebviewToHostMessage): void {
  vscode.postMessage(msg);
}

// Persistent shell DOM elements mounted ONCE so live treeVersion pushes never wipe focus, typing, or scroll.
let targetSelectEl: HTMLSelectElement;
let customUrlInputEl: HTMLInputElement;
let connectBtnEl: HTMLButtonElement;
let toggleBtns: Record<keyof OverlayToggleState, HTMLButtonElement>;
let themeBtnEl: HTMLButtonElement;
let clearAllBtnEl: HTMLButtonElement;
let hudPillEl: HTMLElement;
let errorBannerEl: HTMLElement;
let tabButtons: Record<InspectorTabId, HTMLButtonElement>;
let inspectorSplitEl: HTMLElement;
let profilerTabPaneEl: HTMLElement;
let vramTabPaneEl: HTMLElement;
let networkTabPaneEl: HTMLElement;
let treeListEl: HTMLElement;
let inspectorPaneEl: HTMLElement;
let inspectorEmptyEl: HTMLElement;
let inspectorHeaderSlot: HTMLElement;
let inspectorBoxModelSlot: HTMLElement;
let inspectorFormSlot: HTMLElement;
let inspectorDetailsSlot: HTMLElement;
let renderedInspectorKey: string | null = null;
let activeInlineEdge: BoxEdgeKey | null = null;
let pendingOverrideCommit = false;

function mountShell(): void {
  appRoot.innerHTML = '';
  const shell = el('div', 'shell');

  const bar = el('div', 'toolbar');
  const row1 = el('div', 'toolbar-row');

  targetSelectEl = document.createElement('select');
  targetSelectEl.className = 'target-select';
  targetSelectEl.addEventListener('change', () => {
    state.selectedTargetId = targetSelectEl.value;
  });
  row1.appendChild(targetSelectEl);

  customUrlInputEl = document.createElement('input');
  customUrlInputEl.type = 'text';
  customUrlInputEl.className = 'url-input';
  customUrlInputEl.placeholder = 'Optional ws://127.0.0.1:5921/';
  customUrlInputEl.addEventListener('input', () => {
    state.customUrl = customUrlInputEl.value;
  });
  row1.appendChild(customUrlInputEl);

  row1.appendChild(button('Refresh', () => post({ type: 'refreshTargets' })));

  connectBtnEl = button('Attach', () => {
    if (state.connected) {
      post({ type: 'disconnect' });
    } else {
      post({ type: 'connect', targetId: state.selectedTargetId, customUrl: state.customUrl || undefined });
    }
  }, 'btn-primary');
  row1.appendChild(connectBtnEl);
  bar.appendChild(row1);

  const row2 = el('div', 'toolbar-row');
  const mkToggle = (label: string, key: keyof OverlayToggleState) => {
    const b = button(label, () => {
      const next: OverlayToggleState = { ...state.overlay, [key]: !state.overlay[key] };
      post({ type: 'setOverlay', overlay: next });
    }, 'btn-toggle');
    row2.appendChild(b);
    return b;
  };
  toggleBtns = {
    pickMode: mkToggle('Pick', 'pickMode'),
    showBoxModel: mkToggle('Box', 'showBoxModel'),
    showSafeAreas: mkToggle('Safe', 'showSafeAreas'),
    showMemoizationFlash: mkToggle('Memo', 'showMemoizationFlash'),
    showHud: mkToggle('HUD', 'showHud'),
  };

  themeBtnEl = button('Theme: Dark', () => post({ type: 'toggleTheme' }));
  row2.appendChild(themeBtnEl);

  clearAllBtnEl = button('Reset All', () => post({ type: 'clearAllOverrides' }));
  row2.appendChild(clearAllBtnEl);

  hudPillEl = el('span', 'hud-pill');
  hudPillEl.id = 'hud-pill';
  hudPillEl.textContent = state.statusText;
  row2.appendChild(hudPillEl);
  bar.appendChild(row2);
  shell.appendChild(bar);

  errorBannerEl = el('div', 'error-banner');
  errorBannerEl.id = 'error-banner';
  errorBannerEl.style.display = 'none';
  shell.appendChild(errorBannerEl);

  const tabBar = el('div', 'tab-bar');
  const mkTab = (id: InspectorTabId, label: string) => {
    const b = button(label, () => {
      state.activeTab = id;
      syncActiveTabVisibility();
      post({ type: 'setActiveTab', tab: id });
    }, 'tab-btn');
    tabBar.appendChild(b);
    return b;
  };
  tabButtons = {
    inspector: mkTab('inspector', 'Inspector'),
    profiler: mkTab('profiler', 'Profiler'),
    vram: mkTab('vram', 'VRAM'),
    network: mkTab('network', 'Network'),
  };
  shell.appendChild(tabBar);

  inspectorSplitEl = el('div', 'split');
  const split = inspectorSplitEl;

  const treePane = el('div', 'pane tree-pane');
  const search = document.createElement('input');
  search.type = 'search';
  search.className = 'search-input';
  search.placeholder = 'Filter by tag, #TestId, text, or role…';
  search.addEventListener('input', () => {
    state.searchQuery = search.value;
    renderTreeList();
  });
  treePane.appendChild(search);

  treeListEl = el('div', 'tree-list');
  treeListEl.id = 'tree-list';
  treePane.appendChild(treeListEl);
  split.appendChild(treePane);

  inspectorPaneEl = el('div', 'pane inspector-pane');
  inspectorEmptyEl = el('div', 'empty-state');
  inspectorEmptyEl.textContent = 'Select a node in the Visual Tree or enable Pick Mode to inspect.';
  inspectorHeaderSlot = el('div', 'inspector-slot');
  inspectorBoxModelSlot = el('div', 'inspector-slot');
  inspectorFormSlot = el('div', 'inspector-slot');
  inspectorDetailsSlot = el('div', 'inspector-slot');
  inspectorPaneEl.appendChild(inspectorEmptyEl);
  inspectorPaneEl.appendChild(inspectorHeaderSlot);
  inspectorPaneEl.appendChild(inspectorBoxModelSlot);
  inspectorPaneEl.appendChild(inspectorFormSlot);
  inspectorPaneEl.appendChild(inspectorDetailsSlot);
  split.appendChild(inspectorPaneEl);

  shell.appendChild(split);

  profilerTabPaneEl = el('div', 'tab-pane');
  vramTabPaneEl = el('div', 'tab-pane');
  networkTabPaneEl = el('div', 'tab-pane');
  shell.appendChild(profilerTabPaneEl);
  shell.appendChild(vramTabPaneEl);
  shell.appendChild(networkTabPaneEl);

  appRoot.appendChild(shell);
  syncActiveTabVisibility();
}

window.addEventListener('message', (event: MessageEvent<HostToWebviewMessage>) => {
  const msg = event.data;
  if (!msg) return;
  if (msg.type === 'hud') {
    state.hudText = msg.hudText;
    hudPillEl.textContent = msg.hudText;
    return;
  }
  if (msg.type === 'error') {
    state.error = msg.message;
    updateErrorBanner();
    return;
  }
  if (msg.type === 'profilerData') {
    state.profilerFrames = msg.profilerFrames ?? null;
    state.memoMisses = msg.memoMisses ?? null;
    state.vram = msg.vram ?? null;
    state.network = msg.network ?? null;
    renderActiveProfilerPane();
    return;
  }
  if (msg.type === 'state') {
    const prevKey = renderedInspectorKey;
    const nextIdentity = msg.selectedIdentity ?? null;
    const nextKey = nextIdentity ? `${nextIdentity.componentId}:${nextIdentity.stableKey}:${nextIdentity.nodeIndex}` : null;
    const sameIdentity = prevKey !== null && prevKey === nextKey;
    const activeEl = document.activeElement;
    const isEditingBoxModel = sameIdentity && activeInlineEdge !== null;
    const isEditingOverrideText =
      sameIdentity &&
      !pendingOverrideCommit &&
      activeEl instanceof HTMLInputElement &&
      activeEl.type === 'text' &&
      inspectorFormSlot.contains(activeEl);
    pendingOverrideCommit = false;

    state.connected = msg.connected;
    state.statusText = msg.statusText;
    state.targets = msg.targets;
    state.selectedTargetId = msg.selectedTargetId;
    state.tree = msg.tree ?? null;
    state.selectedIdentity = nextIdentity;
    state.inspection = msg.inspection ?? null;
    state.activeOverrideKeys = new Set(msg.activeOverrideKeys);
    state.overlay = msg.overlay;
    state.themeMode = msg.themeMode;
    state.hudText = msg.hudText;
    state.error = msg.error ?? null;
    if (msg.activeTab) {
      state.activeTab = msg.activeTab;
    }
    state.profilerFrames = msg.profilerFrames ?? state.profilerFrames;
    state.memoMisses = msg.memoMisses ?? state.memoMisses;
    state.vram = msg.vram ?? state.vram;
    state.network = msg.network ?? state.network;
    if (!msg.connected) {
      state.profilerFrames = null;
      state.memoMisses = null;
      state.vram = null;
      state.network = null;
    }

    if (!sameIdentity || !isEditingOverrideText) {
      state.draftPatch = { ...(msg.inspection?.activeStyleOverridePatch ?? {}) };
    }

    syncToolbar();
    syncActiveTabVisibility();
    updateErrorBanner();
    renderTreeList();

    if (!sameIdentity) {
      renderedInspectorKey = nextKey;
      activeInlineEdge = null;
    }

    renderInspectorPane({
      preserveBoxModel: isEditingBoxModel,
      preserveOverrideForm: isEditingOverrideText,
    });
    renderActiveProfilerPane();
  }
});

function syncActiveTabVisibility(): void {
  const tabs: InspectorTabId[] = ['inspector', 'profiler', 'vram', 'network'];
  for (const id of tabs) {
    tabButtons[id].classList.toggle('active', state.activeTab === id);
  }
  inspectorSplitEl.style.display = state.activeTab === 'inspector' ? 'flex' : 'none';
  profilerTabPaneEl.style.display = state.activeTab === 'profiler' ? 'block' : 'none';
  vramTabPaneEl.style.display = state.activeTab === 'vram' ? 'block' : 'none';
  networkTabPaneEl.style.display = state.activeTab === 'network' ? 'block' : 'none';
}

function renderActiveProfilerPane(): void {
  const callbacks = {
    onRefresh: () => post({ type: 'refreshActiveTab' }),
    onResetProfiler: () => post({ type: 'resetProfiler' }),
    onClearNetwork: () => post({ type: 'clearNetwork' }),
  };
  if (state.activeTab === 'profiler') {
    renderProfilerTab(profilerTabPaneEl, state.connected, state.profilerFrames, state.memoMisses, callbacks);
  } else if (state.activeTab === 'vram') {
    renderVramTab(vramTabPaneEl, state.connected, state.vram, callbacks);
  } else if (state.activeTab === 'network') {
    renderNetworkTab(
      networkTabPaneEl,
      state.connected,
      state.network,
      state.selectedNetworkSeq,
      (seq) => {
        state.selectedNetworkSeq = seq;
        renderActiveProfilerPane();
      },
      callbacks,
    );
  }
}

function updateErrorBanner(): void {
  errorBannerEl.textContent = state.error ?? '';
  errorBannerEl.style.display = state.error ? 'block' : 'none';
}

function syncToolbar(): void {
  const prevTargetKey = Array.from(targetSelectEl.options)
    .map((o) => `${o.value}|${o.textContent}`)
    .join('\n');
  const nextTargetKey = state.targets.map((t) => `${t.id}|${t.label}`).join('\n');
  if (prevTargetKey !== nextTargetKey) {
    targetSelectEl.innerHTML = '';
    for (const t of state.targets) {
      const opt = document.createElement('option');
      opt.value = t.id;
      opt.textContent = t.label;
      targetSelectEl.appendChild(opt);
    }
  }
  if (state.selectedTargetId && targetSelectEl.value !== state.selectedTargetId) {
    targetSelectEl.value = state.selectedTargetId;
  }

  connectBtnEl.textContent = state.connected ? 'Detach' : 'Attach';
  connectBtnEl.className = state.connected ? 'btn btn-danger' : 'btn btn-primary';

  (Object.keys(toggleBtns) as Array<keyof OverlayToggleState>).forEach((key) => {
    const btn = toggleBtns[key];
    btn.disabled = !state.connected;
    btn.className = state.overlay[key] ? 'btn btn-toggle active' : 'btn btn-toggle';
  });

  themeBtnEl.textContent = `Theme: ${state.themeMode}`;
  themeBtnEl.disabled = !state.connected;
  clearAllBtnEl.disabled = !state.connected;
  hudPillEl.textContent = state.connected ? state.hudText : state.statusText;
}

function renderTreeList(): void {
  const prevScrollTop = treeListEl.scrollTop;
  treeListEl.innerHTML = '';
  if (!state.tree || state.tree.roots.length === 0) {
    const empty = el('div', 'empty-state');
    empty.textContent = state.connected ? 'Empty UI tree.' : 'Attach to a running Ravia app to inspect the live tree.';
    treeListEl.appendChild(empty);
    return;
  }

  const filtered = filterVisualTree(state.tree.roots, state.searchQuery);
  for (const node of filtered) {
    appendTreeNode(treeListEl, node, 0);
  }
  treeListEl.scrollTop = prevScrollTop;
}

function appendTreeNode(container: HTMLElement, item: FilteredTreeNode, depth: number): void {
  const n = item.node;
  const row = el('div', 'tree-row');
  if (state.selectedIdentity && identityMatches(state.selectedIdentity, n)) {
    row.classList.add('selected');
  }
  row.style.paddingLeft = `${8 + depth * 14}px`;

  const tagSpan = el('span', 'tree-tag');
  tagSpan.textContent = formatPrimaryTag(n);
  row.appendChild(tagSpan);

  if (n.testId) {
    const idSpan = el('span', 'tree-testid');
    idSpan.textContent = `#${n.testId}`;
    row.appendChild(idSpan);
  }

  if (n.text) {
    const txtSpan = el('span', 'tree-text');
    const clean = n.text.replace(/\s+/g, ' ').trim();
    txtSpan.textContent = `"${clean.length > 26 ? clean.slice(0, 26) + '…' : clean}"`;
    row.appendChild(txtSpan);
  }

  const dimSpan = el('span', 'tree-dim');
  dimSpan.textContent = `${Math.round(n.bounds.width)}×${Math.round(n.bounds.height)}`;
  row.appendChild(dimSpan);

  if (!n.isVisible) {
    row.appendChild(badge('hidden', 'badge-muted'));
  }
  if (n.componentId && n.stableKey && state.activeOverrideKeys.has(overrideKey(n.componentId, n.stableKey))) {
    row.appendChild(badge('override', 'badge-accent'));
  }

  const identity = nodeIdentityOf(n);
  row.addEventListener('click', () => post({ type: 'selectNode', identity }));
  row.addEventListener('dblclick', () => post({ type: 'jumpToNodeSource', identity }));
  container.appendChild(row);

  for (const child of item.children) {
    appendTreeNode(container, child, depth + 1);
  }
}

function renderInspectorPane(opts: { preserveBoxModel?: boolean; preserveOverrideForm?: boolean } = {}): void {
  const prevScrollTop = inspectorPaneEl.scrollTop;
  const insp = state.inspection;
  if (!insp) {
    inspectorEmptyEl.style.display = 'block';
    inspectorHeaderSlot.innerHTML = '';
    inspectorBoxModelSlot.innerHTML = '';
    inspectorFormSlot.innerHTML = '';
    inspectorDetailsSlot.innerHTML = '';
    return;
  }

  inspectorEmptyEl.style.display = 'none';

  // 1. Source header + Copy Tailwind (always refreshed so badges stay current)
  inspectorHeaderSlot.innerHTML = '';
  const header = el('div', 'source-header');
  const src = insp.source ?? insp.callSiteSource;
  const link = el('button', 'source-link');
  link.type = 'button';
  if (src?.filePath) {
    const fileName = src.filePath.split(/[\\/]/).pop() ?? src.filePath;
    link.textContent = `<${src.tagName}> · ${fileName}:${src.line}`;
    link.title = `${src.filePath}:${src.line}:${src.column}`;
    link.addEventListener('click', () => post({ type: 'jumpToSource', source: src }));
  } else {
    link.textContent = `${formatPrimaryTag(insp.element)} (node #${insp.element.nodeIndex})`;
  }
  header.appendChild(link);

  if (insp.isSubtreeMemoized) header.appendChild(badge('memoized', 'badge-cyan'));
  if (insp.hasStyleOverride) header.appendChild(badge('override', 'badge-accent'));

  header.appendChild(
    button('Copy Tailwind', () => {
      const tw = formatPatchAsTailwind(state.draftPatch) || insp.source?.rawClass || '';
      post({ type: 'copyTailwind', text: tw });
    }),
  );
  inspectorHeaderSlot.appendChild(header);

  // 2. Chrome-style interactive Box Model (preserved only while inline edge input is open)
  if (!opts.preserveBoxModel) {
    inspectorBoxModelSlot.innerHTML = '';
    inspectorBoxModelSlot.appendChild(sectionTitle('Box Model (click edge values to edit inline)'));
    inspectorBoxModelSlot.appendChild(buildBoxModelWidget(insp));
  }

  // 3. Live StyleOverride controls (preserved only while user is actively typing in a text input)
  if (!opts.preserveOverrideForm) {
    inspectorFormSlot.innerHTML = '';
    inspectorFormSlot.appendChild(sectionTitle('Live StyleOverride'));
    inspectorFormSlot.appendChild(buildStyleOverrideForm(insp));
  }

  // 4 & 5. Computed Layout + Component State (always refreshed live)
  inspectorDetailsSlot.innerHTML = '';
  inspectorDetailsSlot.appendChild(sectionTitle('Computed Layout & Visual'));
  inspectorDetailsSlot.appendChild(buildComputedGrid(insp));
  inspectorDetailsSlot.appendChild(sectionTitle('Component State (InspectState)'));
  inspectorDetailsSlot.appendChild(buildStateTable(insp));

  inspectorPaneEl.scrollTop = prevScrollTop;
}

function buildBoxModelWidget(insp: DiagnosticsElementInspection): HTMLElement {
  const bm = insp.boxModel;
  const identity = nodeIdentityOf(insp.element);

  const openInlineEdge = (btn: HTMLButtonElement, edge: BoxEdgeKey, current: number) => {
    activeInlineEdge = edge;
    const input = document.createElement('input');
    input.type = 'text';
    input.className = `bm-inline-input ${Array.from(btn.classList).filter((c) => c.startsWith('bm-') && c !== 'bm-val').join(' ')}`;
    input.value = formatNum(current);
    input.title = `Set ${edge} (Enter to apply, Esc to cancel, blank to clear)`;

    let finished = false;
    const finish = (commit: boolean) => {
      if (finished) return;
      finished = true;
      activeInlineEdge = null;
      const trimmed = input.value.trim();
      if (input.parentElement) {
        input.replaceWith(btn);
      }
      if (!commit) return;
      if (trimmed === '' || trimmed === '-') {
        state.draftPatch = withBoxEdge(state.draftPatch, edge, null);
        post({ type: 'applyPatch', identity, patch: state.draftPatch });
        return;
      }
      const num = Number.parseFloat(trimmed);
      if (!Number.isFinite(num) || num < 0) {
        state.error = `Invalid non-negative number for ${edge}: '${trimmed}'`;
        updateErrorBanner();
        return;
      }
      state.error = null;
      updateErrorBanner();
      state.draftPatch = withBoxEdge(state.draftPatch, edge, num);
      post({ type: 'applyPatch', identity, patch: state.draftPatch });
    };

    input.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        finish(true);
      } else if (e.key === 'Escape') {
        e.preventDefault();
        finish(false);
      }
    });
    input.addEventListener('blur', () => finish(true));

    btn.replaceWith(input);
    input.focus();
    input.select();
  };

  const marginBox = el('div', 'bm-layer bm-margin');
  marginBox.appendChild(bmLabel('margin'));
  marginBox.appendChild(bmEdge('bm-top', bm.marginTop, (b) => openInlineEdge(b, 'marginTop', bm.marginTop)));
  marginBox.appendChild(bmEdge('bm-right', bm.marginRight, (b) => openInlineEdge(b, 'marginRight', bm.marginRight)));
  marginBox.appendChild(bmEdge('bm-bottom', bm.marginBottom, (b) => openInlineEdge(b, 'marginBottom', bm.marginBottom)));
  marginBox.appendChild(bmEdge('bm-left', bm.marginLeft, (b) => openInlineEdge(b, 'marginLeft', bm.marginLeft)));

  const borderBox = el('div', 'bm-layer bm-border');
  borderBox.appendChild(bmLabel('border'));
  borderBox.appendChild(bmEdge('bm-top', bm.borderWidth, (b) => openInlineEdge(b, 'borderWidth', bm.borderWidth)));

  const paddingBox = el('div', 'bm-layer bm-padding');
  paddingBox.appendChild(bmLabel('padding'));
  paddingBox.appendChild(bmEdge('bm-top', bm.paddingTop, (b) => openInlineEdge(b, 'paddingTop', bm.paddingTop)));
  paddingBox.appendChild(bmEdge('bm-right', bm.paddingRight, (b) => openInlineEdge(b, 'paddingRight', bm.paddingRight)));
  paddingBox.appendChild(bmEdge('bm-bottom', bm.paddingBottom, (b) => openInlineEdge(b, 'paddingBottom', bm.paddingBottom)));
  paddingBox.appendChild(bmEdge('bm-left', bm.paddingLeft, (b) => openInlineEdge(b, 'paddingLeft', bm.paddingLeft)));

  const contentBox = el('div', 'bm-layer bm-content');
  contentBox.textContent = `${formatNum(bm.contentBounds.width)} × ${formatNum(bm.contentBounds.height)}`;

  paddingBox.appendChild(contentBox);
  borderBox.appendChild(paddingBox);
  marginBox.appendChild(borderBox);
  return marginBox;
}

function bmLabel(text: string): HTMLElement {
  const s = el('span', 'bm-label');
  s.textContent = text;
  return s;
}

function bmEdge(posClass: string, val: number, onClick: (btn: HTMLButtonElement) => void): HTMLButtonElement {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = `bm-val ${posClass}`;
  b.textContent = formatNum(val);
  b.addEventListener('click', (e) => {
    e.stopPropagation();
    onClick(b);
  });
  return b;
}

function buildStyleOverrideForm(insp: DiagnosticsElementInspection): HTMLElement {
  const identity = nodeIdentityOf(insp.element);
  const form = el('div', 'override-form');

  const twRow = el('div', 'tw-row');
  const twInput = document.createElement('input');
  twInput.type = 'text';
  twInput.className = 'tw-input';
  twInput.placeholder = 'Tailwind classes (e.g. px-6 rounded-xl bg-accent opacity-90)';
  twInput.value = state.draftPatch.tailwindClasses ?? '';
  twRow.appendChild(twInput);

  const grid = el('div', 'prop-grid');
  const allInputs: HTMLInputElement[] = [twInput];
  const addField = (label: string, val: string) => {
    const wrap = el('label', 'prop-field');
    wrap.appendChild(document.createTextNode(label));
    const inp = document.createElement('input');
    inp.type = 'text';
    inp.value = val;
    wrap.appendChild(inp);
    grid.appendChild(wrap);
    allInputs.push(inp);
    return inp;
  };

  const gapInp = addField('Gap', typeof state.draftPatch.gap === 'number' ? formatNum(state.draftPatch.gap) : '');
  const wInp = addField('Width', typeof state.draftPatch.width === 'number' ? formatNum(state.draftPatch.width) : '');
  const hInp = addField('Height', typeof state.draftPatch.height === 'number' ? formatNum(state.draftPatch.height) : '');
  const radInp = addField('Radius', typeof state.draftPatch.borderRadius === 'number' ? formatNum(state.draftPatch.borderRadius) : '');
  const opInp = addField('Opacity', typeof state.draftPatch.opacity === 'number' ? state.draftPatch.opacity.toFixed(2) : '');
  const bgInp = addField('Bg', state.draftPatch.background ?? '');
  const txtInp = addField('Text', state.draftPatch.textColor ?? '');
  const brdInp = addField('Border', state.draftPatch.borderColor ?? '');

  const hiddenLabel = el('label', 'hidden-toggle');
  const hiddenCb = document.createElement('input');
  hiddenCb.type = 'checkbox';
  hiddenCb.checked = Boolean(state.draftPatch.displayNone);
  hiddenLabel.appendChild(hiddenCb);
  hiddenLabel.appendChild(document.createTextNode(' Hidden (DisplayNone)'));

  const submit = () => {
    const parseOptNum = (raw: string, label: string): number | null | 'invalid' => {
      const t = raw.trim();
      if (!t) return null;
      const n = Number.parseFloat(t);
      if (!Number.isFinite(n)) {
        state.error = `Invalid finite number for ${label}: '${t}'`;
        updateErrorBanner();
        return 'invalid';
      }
      return n;
    };
    const gap = parseOptNum(gapInp.value, 'Gap');
    const width = parseOptNum(wInp.value, 'Width');
    const height = parseOptNum(hInp.value, 'Height');
    const borderRadius = parseOptNum(radInp.value, 'Radius');
    const opacity = parseOptNum(opInp.value, 'Opacity');
    if (gap === 'invalid' || width === 'invalid' || height === 'invalid' || borderRadius === 'invalid' || opacity === 'invalid') {
      return;
    }

    state.error = null;
    updateErrorBanner();
    const next: StyleOverridePatch = {
      ...state.draftPatch,
      tailwindClasses: twInput.value.trim() || null,
      gap,
      width,
      height,
      borderRadius,
      opacity,
      background: bgInp.value.trim() || null,
      textColor: txtInp.value.trim() || null,
      borderColor: brdInp.value.trim() || null,
      displayNone: hiddenCb.checked ? true : null,
    };
    state.draftPatch = next;
    pendingOverrideCommit = true;
    post({ type: 'applyPatch', identity, patch: next });
  };

  for (const inp of allInputs) {
    inp.addEventListener('input', () => {
      pendingOverrideCommit = false;
    });
    inp.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        submit();
      }
    });
  }
  hiddenCb.addEventListener('change', submit);

  twRow.appendChild(button('Apply', submit, 'btn-primary'));
  twRow.appendChild(
    button('Reset', () => {
      pendingOverrideCommit = true;
      post({ type: 'clearOverride', identity });
    }),
  );

  form.appendChild(twRow);
  form.appendChild(grid);
  form.appendChild(hiddenLabel);
  return form;
}

function buildComputedGrid(insp: DiagnosticsElementInspection): HTMLElement {
  const cs = insp.computedStyle;
  const elNode = insp.element;
  const tbl = document.createElement('table');
  tbl.className = 'kv-table';
  const rows: Array<[string, string]> = [
    ['Bounds', `${Math.round(elNode.bounds.x)}, ${Math.round(elNode.bounds.y)} · ${Math.round(elNode.bounds.width)}×${Math.round(elNode.bounds.height)}`],
    ['Layout', `${cs?.isGrid ? 'Grid' : `Flex (${cs?.direction ?? 'Row'})`} · ${cs?.justifyContent ?? '-'} / ${cs?.alignItems ?? '-'}`],
    ['Size & Gap', `W=${cs?.widthSpec ?? 'auto'} · H=${cs?.heightSpec ?? 'auto'} · Gap=${cs ? `${formatNum(cs.gapRow)}/${formatNum(cs.gapColumn)}` : '0'}`],
    ['Flex', `grow=${cs?.flexGrow ?? 0} · shrink=${cs?.flexShrink ?? 1} · ${cs?.flexWrap ?? 'NoWrap'}`],
    ['Colors', `bg=${elNode.backgroundColorHex ?? 'none'} · text=${elNode.textColorHex ?? 'none'} · border=${cs?.borderColorHex ?? 'none'}`],
    ['Visual', `opacity=${elNode.effectiveOpacity.toFixed(2)} · overflow=${elNode.overflow ?? 'Visible'} · font=${Math.round(elNode.fontSize)}px/${elNode.fontWeight}`],
  ];
  for (const [k, v] of rows) {
    const tr = document.createElement('tr');
    const tdK = document.createElement('td');
    tdK.className = 'kv-key';
    tdK.textContent = k;
    const tdV = document.createElement('td');
    tdV.textContent = v;
    tr.appendChild(tdK);
    tr.appendChild(tdV);
    tbl.appendChild(tr);
  }
  return tbl;
}

function buildStateTable(insp: DiagnosticsElementInspection): HTMLElement {
  if (insp.componentState.length === 0) {
    const empty = el('div', 'empty-inline');
    empty.textContent = 'No component state entries.';
    return empty;
  }
  const tbl = document.createElement('table');
  tbl.className = 'state-table';
  const thead = document.createElement('thead');
  const hr = document.createElement('tr');
  for (const col of ['Name', 'Kind', 'Type', 'Value']) {
    const th = document.createElement('th');
    th.textContent = col;
    hr.appendChild(th);
  }
  thead.appendChild(hr);
  tbl.appendChild(thead);

  const tbody = document.createElement('tbody');
  for (const entry of insp.componentState) {
    const tr = document.createElement('tr');
    for (const val of [entry.name, entry.kind, entry.typeName, entry.displayValue ?? 'null']) {
      const td = document.createElement('td');
      td.textContent = val;
      tr.appendChild(td);
    }
    tbody.appendChild(tr);
  }
  tbl.appendChild(tbody);
  return tbl;
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  return node;
}

function sectionTitle(text: string): HTMLElement {
  const h = el('div', 'section-title');
  h.textContent = text;
  return h;
}

function badge(text: string, cls: string): HTMLElement {
  const b = el('span', `badge ${cls}`);
  b.textContent = text;
  return b;
}

function button(label: string, onClick: () => void, cls = ''): HTMLButtonElement {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = `btn ${cls}`.trim();
  b.textContent = label;
  b.addEventListener('click', onClick);
  return b;
}

mountShell();
syncToolbar();
renderTreeList();
renderInspectorPane();
post({ type: 'ready' });
