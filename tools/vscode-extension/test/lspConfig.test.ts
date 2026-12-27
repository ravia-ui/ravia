import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import * as path from 'node:path';
import test from 'node:test';
import {
  isRaviaManagedStylesheetPath,
  RAVIA_LSP_DOCUMENT_SELECTOR,
  RAVIA_LSP_WATCHER_SPECS,
} from '../src/lspConfig';

test('VS Code package.json activationEvents include .ravia.css and ravia.theme.css', () => {
  const pkgPath = path.resolve(__dirname, '..', 'package.json');
  const pkg = JSON.parse(fs.readFileSync(pkgPath, 'utf8')) as { activationEvents: string[] };
  assert.ok(pkg.activationEvents.includes('workspaceContains:**/*.ravia.css'));
  assert.ok(pkg.activationEvents.includes('workspaceContains:**/ravia.theme.css'));
});

test('LSP documentSelector opens .ravia, *.ravia.css, and ravia.theme.css while leaving ordinary .css untouched', () => {
  assert.deepEqual(RAVIA_LSP_DOCUMENT_SELECTOR, [
    { scheme: 'file', language: 'ravia' },
    { scheme: 'file', pattern: '**/*.ravia.css' },
    { scheme: 'file', pattern: '**/ravia.theme.css' },
  ]);

  assert.equal(
    RAVIA_LSP_DOCUMENT_SELECTOR.some((s) => s.language === 'css' || s.pattern === '**/*.css'),
    false,
  );

  assert.equal(isRaviaManagedStylesheetPath('/repo/Styles/Glass.ravia.css'), true);
  assert.equal(isRaviaManagedStylesheetPath('C:\\repo\\Styles\\Default.ravia.css'), true);
  assert.equal(isRaviaManagedStylesheetPath('/repo/ravia.theme.css'), true);
  assert.equal(isRaviaManagedStylesheetPath('/repo/app.css'), false);
  assert.equal(isRaviaManagedStylesheetPath('/repo/Styles/theme.css'), false);
  assert.equal(isRaviaManagedStylesheetPath('/repo/my-ravia.theme.css'), false);
});

test('LSP file watchers include filtered .ravia.css and ravia.theme.css globs', () => {
  const globs = RAVIA_LSP_WATCHER_SPECS.map((w) => w.glob);
  assert.ok(globs.includes('**/*.ravia.css'));
  assert.ok(globs.includes('**/ravia.theme.css'));
  assert.equal(
    RAVIA_LSP_WATCHER_SPECS.find((w) => w.glob === '**/*.ravia.css')?.forwardCoalescedObjImports,
    false,
  );
  assert.equal(
    RAVIA_LSP_WATCHER_SPECS.find((w) => w.glob === '**/ravia.theme.css')?.forwardCoalescedObjImports,
    false,
  );
});
