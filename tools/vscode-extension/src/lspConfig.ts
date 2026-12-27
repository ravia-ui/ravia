export interface RaviaDocumentSelectorEntry {
  readonly scheme: string;
  readonly language?: string;
  readonly pattern?: string;
}

export interface RaviaWatcherSpec {
  readonly glob: string;
  readonly forwardCoalescedObjImports: boolean;
}

export const RAVIA_LSP_DOCUMENT_SELECTOR: readonly RaviaDocumentSelectorEntry[] = [
  { scheme: 'file', language: 'ravia' },
  { scheme: 'file', pattern: '**/*.ravia.css' },
  { scheme: 'file', pattern: '**/ravia.theme.css' },
];

export const RAVIA_LSP_WATCHER_SPECS: readonly RaviaWatcherSpec[] = [
  { glob: '**/*.cs', forwardCoalescedObjImports: false },
  { glob: '**/*.csproj', forwardCoalescedObjImports: false },
  { glob: '**/*.{props,targets}', forwardCoalescedObjImports: true },
  { glob: '**/*.ravia', forwardCoalescedObjImports: false },
  { glob: '**/*.ravia.css', forwardCoalescedObjImports: false },
  { glob: '**/ravia.theme.css', forwardCoalescedObjImports: false },
  { glob: '**/ravia.theme.json', forwardCoalescedObjImports: false },
];

export function isRaviaManagedStylesheetPath(filePath: string): boolean {
  if (!filePath) {
    return false;
  }

  const normalized = filePath.replace(/\\/g, '/').toLowerCase();
  if (normalized.endsWith('.ravia.css')) {
    return true;
  }

  const lastSlash = normalized.lastIndexOf('/');
  const baseName = lastSlash >= 0 ? normalized.slice(lastSlash + 1) : normalized;
  return baseName === 'ravia.theme.css';
}
