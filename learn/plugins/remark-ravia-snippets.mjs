import fs from 'node:fs';
import path from 'node:path';

const SNIPPET_RE = /^\[!code-([a-z0-9_-]+)\[([^\]]*)\]\(([^)]+)\)\]$/i;
const PREFIX_RE = /^\[!code-([a-z0-9_-]+)$/i;

/**
 * Remark plugin that resolves DocFX-style compile-checked snippet includes:
 *   [!code-csharp[CounterCard.razor.cs](../../../snippets/Ravia.Learn.Snippets/CounterCard.razor.cs#Region)]
 *   [!code-razor[App.razor](../../../../samples/Ravia.Samples.M2a/App.razor)]
 * Throws at build time if a snippet file or #region is missing, keeping docs 100% in sync with code.
 */
export function remarkRaviaSnippets() {
  return (tree, file) => {
    const fileDir = file.dirname || (file.path ? path.dirname(file.path) : process.cwd());
    visitNode(tree, fileDir);
  };
}

function parseSnippetParagraph(child) {
  if (child.type !== 'paragraph' || !Array.isArray(child.children) || child.children.length === 0) {
    return null;
  }

  // Case 1: Single literal text node (if brackets were not parsed as a link)
  if (child.children.length === 1 && child.children[0].type === 'text') {
    const raw = child.children[0].value.trim();
    const match = SNIPPET_RE.exec(raw);
    if (match) {
      return { rawLang: match[1], title: match[2], spec: match[3] };
    }
    if (raw.startsWith('[!code-')) {
      throw new Error(`[remark-ravia-snippets] Malformed snippet directive: ${raw}`);
    }
    return null;
  }

  // Case 2: CommonMark parses [!code-lang[Title](path)] as [text("[!code-lang"), link(url, [text("Title")]), text("]")]
  if (
    child.children.length === 3 &&
    child.children[0].type === 'text' &&
    child.children[1].type === 'link' &&
    child.children[2].type === 'text' &&
    child.children[2].value.trim() === ']'
  ) {
    const prefixMatch = PREFIX_RE.exec(child.children[0].value.trim());
    if (prefixMatch) {
      const linkNode = child.children[1];
      const title = extractPlainText(linkNode).trim();
      const spec = decodeURIComponent(linkNode.url || '').trim();
      return { rawLang: prefixMatch[1], title, spec };
    }
  }

  // Guard: never silently let a broken [!code- directive render as literal text
  if (child.children[0].type === 'text' && child.children[0].value.trim().startsWith('[!code-')) {
    throw new Error(
      `[remark-ravia-snippets] Unparsed snippet directive starting with "${child.children[0].value.trim()}"`
    );
  }

  return null;
}

function extractPlainText(node) {
  if (!node) return '';
  if (typeof node.value === 'string') return node.value;
  if (Array.isArray(node.children)) {
    return node.children.map(extractPlainText).join('');
  }
  return '';
}

function visitNode(node, fileDir) {
  if (!node || !Array.isArray(node.children)) {
    return;
  }

  for (let i = 0; i < node.children.length; i++) {
    const child = node.children[i];
    const parsed = parseSnippetParagraph(child);
    if (parsed) {
      const { rawLang, title, spec } = parsed;
      const [relPath, regionName] = spec.split('#');
      const absPath = path.resolve(fileDir, relPath);
      if (!fs.existsSync(absPath)) {
        throw new Error(`[remark-ravia-snippets] Missing snippet file: ${absPath} (referenced from ${fileDir})`);
      }

      const content = fs.readFileSync(absPath, 'utf8');
      const code = regionName ? extractRegion(content, regionName, absPath) : content.trimEnd();
      const lang = normalizeLang(rawLang);
      const meta = title ? `title="${title}"` : `title="${path.basename(absPath)}"`;

      node.children[i] = {
        type: 'code',
        lang,
        meta,
        value: code,
      };
      continue;
    }

    visitNode(child, fileDir);
  }
}

function normalizeLang(rawLang) {
  const lower = rawLang.toLowerCase();
  if (lower === 'razor') return 'razor';
  if (lower === 'csharp' || lower === 'cs') return 'csharp';
  return lower;
}

function extractRegion(content, regionName, absPath) {
  const lines = content.replace(/\r\n/g, '\n').split('\n');
  const startRe = new RegExp(`^\\s*#region\\s+${escapeRe(regionName)}\\s*$`);
  const endRe = /^\s*#endregion\b/;

  let startIdx = -1;
  let endIdx = -1;
  for (let i = 0; i < lines.length; i++) {
    if (startIdx < 0) {
      if (startRe.test(lines[i])) {
        startIdx = i + 1;
      }
    } else if (endRe.test(lines[i])) {
      endIdx = i;
      break;
    }
  }

  if (startIdx < 0 || endIdx < 0) {
    throw new Error(`[remark-ravia-snippets] Region '#region ${regionName}' not found in ${absPath}`);
  }

  const slice = lines.slice(startIdx, endIdx);
  let minIndent = Infinity;
  for (const line of slice) {
    if (line.trim().length > 0) {
      const indent = line.match(/^\s*/)[0].length;
      if (indent < minIndent) minIndent = indent;
    }
  }

  if (!Number.isFinite(minIndent)) minIndent = 0;
  return slice.map((l) => l.slice(minIndent)).join('\n').trimEnd();
}

function escapeRe(s) {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}
