import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const LEARN_ROOT = path.resolve(__dirname, '..');

const DEFAULT_SITE_URL = 'https://ravia-ui.github.io';
const DEFAULT_BASE_PATH = '/ravia';
const SNIPPET_LINE_RE = /^\[!code-([a-z0-9_-]+)\[([^\]]*)\]\(([^)]+)\)\]$/i;

function asciiCompare(a, b) {
  return a < b ? -1 : a > b ? 1 : 0;
}

function normalizeBaseUrl(siteUrl, basePath) {
  const cleanSite = (siteUrl || DEFAULT_SITE_URL).replace(/\/+$/, '');
  const cleanBase = basePath
    ? '/' + basePath.replace(/^\/+|\/+$/g, '')
    : '';
  return `${cleanSite}${cleanBase}`;
}

function parseFrontmatter(raw) {
  const text = raw.replace(/\r\n/g, '\n');
  if (!text.startsWith('---\n')) {
    return { data: {}, body: text };
  }
  const endIdx = text.indexOf('\n---\n', 4);
  if (endIdx < 0) {
    return { data: {}, body: text };
  }
  const fmRaw = text.slice(4, endIdx);
  const body = text.slice(endIdx + 5);
  const data = {};
  const lines = fmRaw.split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (!line || /^\s/.test(line) || line.trimStart().startsWith('#')) {
      continue;
    }
    const colonIdx = line.indexOf(':');
    if (colonIdx <= 0) continue;
    const key = line.slice(0, colonIdx).trim();
    let val = line.slice(colonIdx + 1).trim();
    if (val === '>' || val === '>-' || val === '|' || val === '|-') {
      const chunks = [];
      while (i + 1 < lines.length && (/^\s+/.test(lines[i + 1]) || lines[i + 1].trim() === '')) {
        i++;
        chunks.push(lines[i].trim());
      }
      val = chunks.filter(Boolean).join(val.startsWith('|') ? '\n' : ' ');
    } else if (
      (val.startsWith('"') && val.endsWith('"') && val.length >= 2) ||
      (val.startsWith("'") && val.endsWith("'") && val.length >= 2)
    ) {
      val = val.slice(1, -1).replace(/\\"/g, '"').replace(/''/g, "'");
    }
    data[key] = val;
  }
  return { data, body };
}

function extractRegion(content, regionName, absPath) {
  const lines = content.replace(/\r\n/g, '\n').split('\n');
  const escaped = regionName.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const startRe = new RegExp(`^\\s*#region\\s+${escaped}\\s*$`);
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
    throw new Error(`[generate-llms-txt] Region '#region ${regionName}' not found in ${absPath}`);
  }

  const slice = lines.slice(startIdx, endIdx);
  let minIndent = Infinity;
  for (const line of slice) {
    if (line.trim().length > 0) {
      const m = line.match(/^\s*/);
      const indent = m ? m[0].length : 0;
      if (indent < minIndent) minIndent = indent;
    }
  }
  if (!Number.isFinite(minIndent)) minIndent = 0;
  return slice.map((l) => l.slice(minIndent)).join('\n').trimEnd();
}

function normalizeLang(rawLang) {
  const lower = rawLang.toLowerCase();
  if (lower === 'razor' || lower === 'ravia') return 'razor';
  if (lower === 'cs' || lower === 'csharp') return 'csharp';
  return lower;
}

function rewriteRootRelativeLinks(line, baseUrl, basePathPrefix) {
  return line.replace(/(!?\[[^\]]*\])\(\/([^)\s]+)\)/g, (match, label, target) => {
    if (target.startsWith('/')) {
      return match;
    }
    const cleanTarget =
      basePathPrefix && target.startsWith(`${basePathPrefix}/`)
        ? target.slice(basePathPrefix.length + 1)
        : target;
    return `${label}(${baseUrl}/${cleanTarget})`;
  });
}

function resolveBody(body, fileAbsPath, baseUrl, basePathPrefix) {
  const fileDir = path.dirname(fileAbsPath);
  const lines = body.replace(/\r\n/g, '\n').split('\n');
  const out = [];
  let inFence = false;

  for (const line of lines) {
    const trimmed = line.trim();
    if (trimmed.startsWith('```') || trimmed.startsWith('~~~')) {
      inFence = !inFence;
      out.push(line);
      continue;
    }

    if (!inFence && /^import\s+.+\s+from\s+['"][^'"]+['"];?\s*$/.test(trimmed)) {
      continue;
    }

    if (!inFence && trimmed.startsWith('[!code-')) {
      const m = SNIPPET_LINE_RE.exec(trimmed);
      if (!m) {
        throw new Error(`[generate-llms-txt] Unparsed snippet directive in ${fileAbsPath}: ${trimmed}`);
      }
      const rawLang = m[1];
      const spec = decodeURIComponent(m[3].trim());
      const [relPath, regionName] = spec.split('#');
      const absSnippet = path.resolve(fileDir, relPath);
      if (!fs.existsSync(absSnippet)) {
        throw new Error(`[generate-llms-txt] Missing snippet file: ${absSnippet} (referenced from ${fileAbsPath})`);
      }
      const snippetContent = fs.readFileSync(absSnippet, 'utf8');
      const code = regionName
        ? extractRegion(snippetContent, regionName, absSnippet)
        : snippetContent.replace(/\r\n/g, '\n').trimEnd();
      const lang = normalizeLang(rawLang);
      out.push(`\`\`\`${lang}`);
      out.push(code);
      out.push('```');
      continue;
    }

    out.push(inFence ? line : rewriteRootRelativeLinks(line, baseUrl, basePathPrefix));
  }

  return out.join('\n').replace(/\n{3,}/g, '\n\n').trim();
}

function walkDocs(dir, baseDir, results) {
  if (!fs.existsSync(dir)) return;
  const entries = fs.readdirSync(dir, { withFileTypes: true });
  entries.sort((a, b) => asciiCompare(a.name, b.name));

  for (const entry of entries) {
    const abs = path.join(dir, entry.name);
    const rel = path.relative(baseDir, abs).split(path.sep).join('/');
    if (entry.isDirectory()) {
      if (rel === 'api' || rel.startsWith('api/')) {
        continue;
      }
      walkDocs(abs, baseDir, results);
    } else if (entry.isFile() && /\.(md|mdx)$/i.test(entry.name)) {
      results.push({ abs, rel });
    }
  }
}

function relPathToRoute(relPath) {
  const withoutExt = relPath.replace(/\.(md|mdx)$/i, '');
  if (withoutExt === 'index') return '/';
  if (withoutExt.endsWith('/index')) {
    return '/' + withoutExt.slice(0, -'/index'.length) + '/';
  }
  return '/' + withoutExt + '/';
}

function classifySection(relPath) {
  const top = relPath.includes('/') ? relPath.slice(0, relPath.indexOf('/')) : 'root';
  switch (top) {
    case 'root':
      return 'Overview';
    case 'getting-started':
      return 'Getting Started';
    case 'concepts':
      return 'Core Concepts';
    case 'guides':
      return 'Guides';
    case 'reference':
      return 'Reference';
    default:
      return top
        .split('-')
        .map((w) => (w.length > 0 ? w[0].toUpperCase() + w.slice(1) : w))
        .join(' ');
  }
}

function extractApiNamespaces(apiDir) {
  if (!apiDir || !fs.existsSync(apiDir)) return [];
  const indexPath = path.join(apiDir, 'index.md');
  const namespaces = [];
  if (fs.existsSync(indexPath)) {
    const raw = fs.readFileSync(indexPath, 'utf8').replace(/\r\n/g, '\n');
    const linkRe = /\[([^\]]+)\]\(([^)]+)\)/g;
    let m;
    while ((m = linkRe.exec(raw)) !== null) {
      const label = m[1].trim();
      const href = m[2].trim();
      if (!label || !href || href.startsWith('http://') || href.startsWith('https://')) {
        continue;
      }
      const cleanHref = href
        .replace(/^\.\//, '')
        .replace(/^\//, '')
        .replace(/\.md$/i, '')
        .replace(/\/+$/, '');
      if (cleanHref.length > 0) {
        const route = cleanHref.startsWith('api/') ? `/${cleanHref}/` : `/api/${cleanHref}/`;
        namespaces.push({ name: label, route });
      }
    }
  }

  // Fallback: list markdown files and namespace subdirectories containing index.md inside apiDir.
  if (namespaces.length === 0) {
    const entries = fs.readdirSync(apiDir, { withFileTypes: true });
    entries.sort((a, b) => asciiCompare(a.name, b.name));
    for (const entry of entries) {
      if (entry.isFile() && entry.name.endsWith('.md') && entry.name !== 'index.md') {
        const slug = entry.name.slice(0, -3);
        namespaces.push({ name: slug, route: `/api/${slug}/` });
      } else if (entry.isDirectory() && fs.existsSync(path.join(apiDir, entry.name, 'index.md'))) {
        namespaces.push({ name: entry.name, route: `/api/${entry.name}/` });
      }
    }
  }

  const seen = new Set();
  const deduped = [];
  for (const ns of namespaces) {
    if (!seen.has(ns.route)) {
      seen.add(ns.route);
      deduped.push(ns);
    }
  }
  deduped.sort((a, b) => asciiCompare(a.name, b.name));
  return deduped;
}

function buildSchemaSummary(schemaJsonPath) {
  if (schemaJsonPath === undefined || schemaJsonPath === null || String(schemaJsonPath).trim().length === 0) {
    return null;
  }
  const absSchema = path.resolve(schemaJsonPath);
  if (!fs.existsSync(absSchema)) {
    throw new Error(`[generate-llms-txt] Schema JSON file not found: ${absSchema}`);
  }
  const raw = JSON.parse(fs.readFileSync(absSchema, 'utf8'));
  const primitives = Array.isArray(raw.primitives)
    ? raw.primitives.map((p) => p.name).filter(Boolean).sort(asciiCompare)
    : [];
  const controls = Array.isArray(raw.builtInComponents)
    ? raw.builtInComponents.map((c) => c.name).filter(Boolean).sort(asciiCompare)
    : [];
  const tokens = Array.isArray(raw.utilityTokens)
    ? raw.utilityTokens.map((t) => t.token).filter(Boolean).sort(asciiCompare)
    : [];
  return { primitives, controls, tokens };
}

/**
 * Deterministically builds `llms.txt` and `llms-full.txt` from Ravia Learn markdown/MDX docs
 * and DocFX-generated API index, writing both files to `outDir` when specified.
 */
export function buildLlmsDocuments(options = {}) {
  const docsDir = path.resolve(options.docsDir || path.join(LEARN_ROOT, 'src', 'content', 'docs'));
  const apiDir = path.resolve(options.apiDir || path.join(docsDir, 'api'));
  const outDir = options.outDir ? path.resolve(options.outDir) : path.join(LEARN_ROOT, '_site');
  const rawBasePath = options.basePath ?? DEFAULT_BASE_PATH;
  const basePathPrefix = rawBasePath ? rawBasePath.replace(/^\/+|\/+$/g, '') : '';
  const baseUrl = normalizeBaseUrl(options.siteUrl || DEFAULT_SITE_URL, rawBasePath);
  const schemaSummary = buildSchemaSummary(options.schemaJsonPath);

  const discovered = [];
  walkDocs(docsDir, docsDir, discovered);
  discovered.sort((a, b) => asciiCompare(a.rel, b.rel));

  const docs = discovered.map(({ abs, rel }) => {
    const raw = fs.readFileSync(abs, 'utf8');
    const { data, body } = parseFrontmatter(raw);
    const title = typeof data.title === 'string' && data.title.trim().length > 0
      ? data.title.trim()
      : path.basename(rel, path.extname(rel));
    const description = typeof data.description === 'string' ? data.description.trim() : '';
    const route = relPathToRoute(rel);
    const url = `${baseUrl}${route}`;
    const section = classifySection(rel);
    const resolvedBody = resolveBody(body, abs, baseUrl, basePathPrefix);
    return { rel, title, description, route, url, section, body: resolvedBody };
  });

  const apiNamespaces = extractApiNamespaces(apiDir);

  const sectionOrder = ['Overview', 'Getting Started', 'Core Concepts', 'Guides', 'Reference'];
  const grouped = new Map();
  for (const doc of docs) {
    if (!grouped.has(doc.section)) {
      grouped.set(doc.section, []);
    }
    grouped.get(doc.section).push(doc);
  }
  const orderedSections = [
    ...sectionOrder.filter((s) => grouped.has(s)),
    ...[...grouped.keys()].filter((s) => !sectionOrder.includes(s)).sort(asciiCompare),
  ];

  const indexLines = [
    '# Ravia UI',
    '',
    '> GPU-accelerated declarative UI framework for C# 15 / .NET 11+ NativeAOT with 0 B/frame steady-state GC, Razor `.ravia` components, compile-time Tailwind utilities, and direct wgpu + Taffy rendering.',
    '',
    `- Full Documentation Corpus: ${baseUrl}/llms-full.txt`,
    '',
  ];

  for (const sec of orderedSections) {
    indexLines.push(`## ${sec}`);
    indexLines.push('');
    const list = grouped.get(sec);
    for (const doc of list) {
      const desc = doc.description ? `: ${doc.description}` : '';
      indexLines.push(`- [${doc.title}](${doc.url})${desc}`);
    }
    indexLines.push('');
  }

  if (apiNamespaces.length > 0) {
    indexLines.push('## API Reference Namespaces');
    indexLines.push('');
    for (const ns of apiNamespaces) {
      indexLines.push(`- [${ns.name}](${baseUrl}${ns.route})`);
    }
    indexLines.push('');
  }

  if (schemaSummary) {
    indexLines.push('## Machine-Readable Schema Summary');
    indexLines.push('');
    if (schemaSummary.primitives.length > 0) {
      indexLines.push(`- Primitives (${schemaSummary.primitives.length}): ${schemaSummary.primitives.join(', ')}`);
    }
    if (schemaSummary.controls.length > 0) {
      indexLines.push(`- Built-In Controls (${schemaSummary.controls.length}): ${schemaSummary.controls.join(', ')}`);
    }
    if (schemaSummary.tokens.length > 0) {
      indexLines.push(`- Utility Tokens (${schemaSummary.tokens.length}): ${schemaSummary.tokens.slice(0, 60).join(', ')}`);
    }
    indexLines.push('');
  }

  const llmsTxt = indexLines.join('\n').trimEnd() + '\n';

  const fullLines = [
    '# Ravia UI — Complete Documentation Corpus',
    '',
    `Canonical index: ${baseUrl}/llms.txt`,
    '',
  ];

  for (const doc of docs) {
    fullLines.push(`---`);
    fullLines.push(`# ${doc.title}`);
    fullLines.push(`Source: ${doc.url}`);
    if (doc.description) {
      fullLines.push(`Summary: ${doc.description}`);
    }
    fullLines.push('');
    fullLines.push(doc.body);
    fullLines.push('');
  }

  if (apiNamespaces.length > 0) {
    fullLines.push('---');
    fullLines.push('# API Reference Namespaces');
    fullLines.push('');
    for (const ns of apiNamespaces) {
      fullLines.push(`- ${ns.name}: ${baseUrl}${ns.route}`);
    }
    fullLines.push('');
  }

  if (schemaSummary) {
    fullLines.push('---');
    fullLines.push('# Schema Tokens & Primitives');
    fullLines.push('');
    if (schemaSummary.primitives.length > 0) {
      fullLines.push(`Primitives: ${schemaSummary.primitives.join(', ')}`);
    }
    if (schemaSummary.controls.length > 0) {
      fullLines.push(`Controls: ${schemaSummary.controls.join(', ')}`);
    }
    if (schemaSummary.tokens.length > 0) {
      fullLines.push(`Tokens: ${schemaSummary.tokens.join(', ')}`);
    }
    fullLines.push('');
  }

  const llmsFullTxt = fullLines.join('\n').trimEnd() + '\n';

  if (options.write !== false) {
    fs.mkdirSync(outDir, { recursive: true });
    fs.writeFileSync(path.join(outDir, 'llms.txt'), llmsTxt, 'utf8');
    fs.writeFileSync(path.join(outDir, 'llms-full.txt'), llmsFullTxt, 'utf8');
  }

  return {
    llmsTxt,
    llmsFullTxt,
    docCount: docs.length,
    apiNamespaceCount: apiNamespaces.length,
    outDir,
  };
}

function parseCliArgs(argv) {
  const opts = {};
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--docs' && i + 1 < argv.length) opts.docsDir = argv[++i];
    else if (arg === '--api' && i + 1 < argv.length) opts.apiDir = argv[++i];
    else if (arg === '--out' && i + 1 < argv.length) opts.outDir = argv[++i];
    else if (arg === '--site-url' && i + 1 < argv.length) opts.siteUrl = argv[++i];
    else if (arg === '--base-path' && i + 1 < argv.length) opts.basePath = argv[++i];
    else if (arg === '--schema' && i + 1 < argv.length) opts.schemaJsonPath = argv[++i];
  }
  return opts;
}

if (process.argv[1] && path.resolve(process.argv[1]) === __filename) {
  const result = buildLlmsDocuments(parseCliArgs(process.argv.slice(2)));
  console.log(
    `[generate-llms-txt] Emitted llms.txt & llms-full.txt (${result.docCount} docs, ${result.apiNamespaceCount} API namespaces) -> ${result.outDir}`
  );
}
