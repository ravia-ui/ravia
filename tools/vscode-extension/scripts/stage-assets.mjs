import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const scriptDir = path.dirname(fileURLToPath(import.meta.url));
const extRoot = path.resolve(scriptDir, '..');
const repoRoot = path.resolve(extRoot, '..', '..');

function copyFileEnsured(src, dest) {
  if (!fs.existsSync(src)) {
    throw new Error(`Missing required source asset: ${src}`);
  }
  fs.mkdirSync(path.dirname(dest), { recursive: true });
  fs.copyFileSync(src, dest);
}

// 1. Shared License, TextMate grammar & language configuration.
copyFileEnsured(
  path.join(repoRoot, 'LICENSE'),
  path.join(extRoot, 'LICENSE'),
);
copyFileEnsured(
  path.join(repoRoot, 'tools', 'grammar', 'ravia.tmLanguage.json'),
  path.join(extRoot, 'syntaxes', 'ravia.tmLanguage.json'),
);
copyFileEnsured(
  path.join(repoRoot, 'tools', 'rider-plugin', 'src', 'main', 'resources', 'textmate', 'language-configuration.json'),
  path.join(extRoot, 'language-configuration.json'),
);

// 2. Shared Ravia file & extension icons.
copyFileEnsured(
  path.join(repoRoot, 'tools', 'rider-plugin', 'src', 'main', 'resources', 'icons', 'raviaFile.svg'),
  path.join(extRoot, 'icons', 'raviaFile.svg'),
);
copyFileEnsured(
  path.join(repoRoot, 'tools', 'rider-plugin', 'src', 'main', 'resources', 'icons', 'raviaFile_dark.svg'),
  path.join(extRoot, 'icons', 'raviaFile_dark.svg'),
);
copyFileEnsured(
  path.join(repoRoot, 'assets', 'brand', 'ravia-nuget-icon-128.png'),
  path.join(extRoot, 'icons', 'ravia-extension-icon.png'),
);
copyFileEnsured(
  path.join(extRoot, 'resources', 'raviaInspectorActivity.svg'),
  path.join(extRoot, 'icons', 'raviaInspectorActivity.svg'),
);

// 3. Bundled Release publish of Ravia.LanguageServer.
const lspSrc = path.join(repoRoot, 'src', 'Ravia.LanguageServer', 'bin', 'Release', 'net11.0', 'publish');
const lspDest = path.join(extRoot, 'lsp');
if (!fs.existsSync(path.join(lspSrc, 'Ravia.LanguageServer.dll'))) {
  throw new Error(`Missing published Ravia.LanguageServer at ${lspSrc}. Run 'make build-lsp' first.`);
}

fs.rmSync(lspDest, { recursive: true, force: true });
fs.cpSync(lspSrc, lspDest, { recursive: true });
console.log('[ravia-vscode] Staged grammar, icons, and Ravia.LanguageServer into tools/vscode-extension/.');
