import { NodeIdentity, StyleOverridePatch, UiTarget, UiTreeNode } from './protocol';

export interface FilteredTreeNode {
  node: UiTreeNode;
  children: FilteredTreeNode[];
}

export type BoxEdgeKey =
  | 'marginTop'
  | 'marginRight'
  | 'marginBottom'
  | 'marginLeft'
  | 'borderWidth'
  | 'paddingTop'
  | 'paddingRight'
  | 'paddingBottom'
  | 'paddingLeft';

export function overrideKey(componentId: number, stableKey: number): string {
  return `${componentId}:${stableKey}`;
}

export function nodeIdentityOf(node: UiTreeNode): NodeIdentity {
  return {
    componentId: node.componentId,
    stableKey: node.stableKey,
    nodeIndex: node.nodeIndex,
  };
}

export function identityMatches(identity: NodeIdentity, node: UiTreeNode): boolean {
  if (identity.componentId !== 0 && identity.stableKey !== 0) {
    return node.componentId === identity.componentId && node.stableKey === identity.stableKey;
  }
  return node.nodeIndex === identity.nodeIndex;
}

export function targetForIdentity(identity: NodeIdentity): UiTarget {
  return {
    kind: 'Element',
    nodeIndex: identity.nodeIndex,
    componentId: identity.componentId,
    stableKey: identity.stableKey,
  };
}

export function filterVisualTree(roots: UiTreeNode[], rawQuery: string): FilteredTreeNode[] {
  const needle = rawQuery.trim().toLowerCase();
  const out: FilteredTreeNode[] = [];
  for (const r of roots) {
    const f = filterNode(r, needle);
    if (f) out.push(f);
  }
  return out;
}

function filterNode(node: UiTreeNode, needle: string): FilteredTreeNode | null {
  const matchedChildren: FilteredTreeNode[] = [];
  for (const c of node.children ?? []) {
    const fc = filterNode(c, needle);
    if (fc) matchedChildren.push(fc);
  }
  if (!needle || nodeMatchesNeedle(node, needle) || matchedChildren.length > 0) {
    return { node, children: matchedChildren };
  }
  return null;
}

function nodeMatchesNeedle(node: UiTreeNode, needle: string): boolean {
  return (
    node.kind.toLowerCase().includes(needle) ||
    (node.testId?.toLowerCase().includes(needle) ?? false) ||
    (node.text?.toLowerCase().includes(needle) ?? false) ||
    (node.ariaLabel?.toLowerCase().includes(needle) ?? false) ||
    (node.role?.toLowerCase().includes(needle) ?? false) ||
    String(node.nodeIndex) === needle
  );
}

export function findNodeByIdentity(roots: UiTreeNode[], identity: NodeIdentity): UiTreeNode | null {
  for (const r of roots) {
    if (identityMatches(identity, r)) return r;
    const found = findNodeByIdentity(r.children ?? [], identity);
    if (found) return found;
  }
  return null;
}

export function formatPrimaryTag(node: UiTreeNode): string {
  return node.kind === 'Container' ? '<Box>' : `<${node.kind}>`;
}

export function withBoxEdge(
  base: StyleOverridePatch | null | undefined,
  edge: BoxEdgeKey,
  value: number | null,
): StyleOverridePatch {
  const next: StyleOverridePatch = { ...(base ?? {}) };
  if (value === null || !Number.isFinite(value)) {
    delete next[edge];
  } else {
    next[edge] = value;
  }
  return next;
}

export function formatPatchAsTailwind(patch: StyleOverridePatch | null | undefined): string {
  if (!patch) return '';
  const tokens: string[] = [];
  if (patch.tailwindClasses?.trim()) tokens.push(patch.tailwindClasses.trim());
  const addPx = (prefix: string, val?: number | null) => {
    if (typeof val === 'number' && Number.isFinite(val)) {
      tokens.push(`${prefix}-[${formatNum(val)}px]`);
    }
  };
  addPx('p', patch.paddingAll);
  addPx('px', patch.paddingX);
  addPx('py', patch.paddingY);
  addPx('pt', patch.paddingTop);
  addPx('pr', patch.paddingRight);
  addPx('pb', patch.paddingBottom);
  addPx('pl', patch.paddingLeft);
  addPx('m', patch.marginAll);
  addPx('mx', patch.marginX);
  addPx('my', patch.marginY);
  addPx('mt', patch.marginTop);
  addPx('mr', patch.marginRight);
  addPx('mb', patch.marginBottom);
  addPx('ml', patch.marginLeft);
  addPx('gap', patch.gap);
  addPx('w', patch.width);
  addPx('h', patch.height);
  addPx('rounded', patch.borderRadius);
  addPx('border', patch.borderWidth);
  if (typeof patch.opacity === 'number' && Number.isFinite(patch.opacity)) {
    tokens.push(`opacity-${Math.round(Math.max(0, Math.min(1, patch.opacity)) * 100)}`);
  }
  if (patch.background?.trim()) {
    const bg = patch.background.trim();
    tokens.push(bg.startsWith('#') ? `bg-[${bg}]` : `bg-${bg}`);
  }
  if (patch.textColor?.trim()) {
    const tc = patch.textColor.trim();
    tokens.push(tc.startsWith('#') ? `text-[${tc}]` : `text-${tc}`);
  }
  if (patch.borderColor?.trim()) {
    const bc = patch.borderColor.trim();
    tokens.push(bc.startsWith('#') ? `border-[${bc}]` : `border-${bc}`);
  }
  if (patch.displayNone) tokens.push('hidden');
  return tokens.join(' ');
}

export function formatNum(v: number): string {
  if (!Number.isFinite(v) || Math.abs(v) < 0.005) return '0';
  const rounded = Math.round(v);
  return Math.abs(v - rounded) < 0.005 ? String(rounded) : v.toFixed(1);
}

export function toZeroBasedPosition(line: number, column: number): { line: number; character: number } {
  return {
    line: Math.max(0, Math.floor(line) - 1),
    character: Math.max(0, Math.floor(column) - 1),
  };
}
