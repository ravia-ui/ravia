import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import yaml from 'js-yaml';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const learnDir = path.resolve(__dirname, '..');
const ymlDir = path.join(learnDir, 'api');
const outDir = path.join(learnDir, 'src', 'content', 'docs', 'api');

function slugifyUid(uid) {
  return uid
    .replace(/`\d+/g, (m) => `-${m.slice(1)}`)
    .replace(/[^a-zA-Z0-9.-]+/g, '-')
    .replace(/\.+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^-|-$/g, '')
    .toLowerCase();
}

function namespaceDirSlug(ns) {
  return (ns || 'global').toLowerCase().replace(/[^a-z0-9]+/g, '-');
}

function cleanText(raw, typeRouteMap) {
  if (!raw) return '';
  let text = String(raw).trim();

  // Convert DocFX <xref href="Uid" data-throw-if-not-resolved="false"></xref>
  text = text.replace(/<xref\s+href="([^"]+)"[^>]*>(.*?)<\/xref>/gi, (_, href, inner) => {
    const uid = decodeURIComponent(href).replace(/\?.*$/, '');
    const display = inner?.trim() || shortNameFromUid(uid);
    const route = typeRouteMap.get(uid) || typeRouteMap.get(uid.replace(/\*$/, ''));
    if (route) {
      return `[\`${display}\`](${route})`;
    }
    return `\`${display}\``;
  });

  // Convert DocFX <a href="...">...</a>
  text = text.replace(/<a\s+href="([^"]+)"[^>]*>(.*?)<\/a>/gi, '[$2]($1)');

  // Inline code / paramref / typeparamref / emphasis
  text = text.replace(/<c>(.*?)<\/c>/gi, '`$1`');
  text = text.replace(/<code(?:\s+[^>]*)?>(.*?)<\/code>/gi, '`$1`');
  text = text.replace(/<(?:em|i)>(.*?)<\/(?:em|i)>/gi, '*$1*');
  text = text.replace(/<(?:strong|b)>(.*?)<\/(?:strong|b)>/gi, '**$1**');
  text = text.replace(/<(?:paramref|typeparamref)\s+name="([^"]+)"\s*\/>/gi, '`$1`');
  text = text.replace(/<see\s+cref="([^"]+)"\s*\/>/gi, (_, cref) => `\`${shortNameFromUid(cref)}\``);
  text = text.replace(/<see\s+langword="([^"]+)"\s*\/>/gi, '`$1`');
  text = text.replace(/<p>/gi, '\n\n').replace(/<\/p>/gi, '');
  text = text.replace(/<br\s*\/?>/gi, ' ');

  // Collapse whitespace gently while preserving paragraphs
  text = text.replace(/\r\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim();
  return escapeStrayHtmlOutsideCode(text);
}

function escapeStrayHtmlOutsideCode(text) {
  const parts = text.split(/(`[^`]*`)/g);
  return parts
    .map((part, idx) => {
      if (idx % 2 === 1) {
        // Inside inline code: decode XML entities emitted by DocFX (<c>&lt;Image&gt;</c>)
        return part
          .replace(/&lt;/g, '<')
          .replace(/&gt;/g, '>')
          .replace(/&quot;/g, '"')
          .replace(/&amp;/g, '&');
      }
      return part.replace(/</g, '&lt;').replace(/>/g, '&gt;');
    })
    .join('');
}

function shortNameFromUid(uid) {
  const cleaned = uid.replace(/^[A-Z]:/, '').replace(/\(.*$/, '');
  const lastDot = cleaned.lastIndexOf('.');
  const name = lastDot >= 0 ? cleaned.slice(lastDot + 1) : cleaned;
  return name.replace(/`(\d+)/g, '<T>');
}

function escapeTableCell(str) {
  return str.replace(/\n+/g, ' ').replace(/\|/g, '\\|').trim();
}

function quoteYaml(str) {
  return JSON.stringify(String(str ?? '').replace(/\s+/g, ' ').trim());
}

function main() {
  if (!fs.existsSync(ymlDir)) {
    throw new Error(`Missing DocFX metadata directory at ${ymlDir}. Run 'dotnet docfx metadata learn/docfx.json' first.`);
  }

  const ymlFiles = fs
    .readdirSync(ymlDir)
    .filter((f) => f.endsWith('.yml') && f !== 'toc.yml')
    .sort();

  const namespaces = [];
  const types = [];

  for (const file of ymlFiles) {
    const raw = fs.readFileSync(path.join(ymlDir, file), 'utf8');
    const doc = yaml.load(raw);
    if (!doc || !Array.isArray(doc.items) || doc.items.length === 0) continue;

    const primary = doc.items[0];
    if (primary.type === 'Namespace') {
      namespaces.push({ file, primary, items: doc.items, references: doc.references || [] });
    } else if (['Class', 'Struct', 'Interface', 'Enum', 'Delegate'].includes(primary.type)) {
      types.push({ file, primary, items: doc.items, references: doc.references || [] });
    }
  }

  // Build UID -> Starlight route map for rich cross-linking
  const typeRouteMap = new Map();
  for (const ns of namespaces) {
    typeRouteMap.set(ns.primary.uid, `/api/${namespaceDirSlug(ns.primary.uid)}/`);
  }
  for (const t of types) {
    const nsSlug = namespaceDirSlug(t.primary.namespace);
    const typeSlug = slugifyUid(t.primary.name || t.primary.uid);
    const route = `/api/${nsSlug}/${typeSlug}/`;
    typeRouteMap.set(t.primary.uid, route);
    for (const member of t.items.slice(1)) {
      if (member.uid) {
        const anchor = slugifyUid(member.name || member.uid);
        typeRouteMap.set(member.uid, `${route}#${anchor}`);
      }
    }
  }

  // Wipe and recreate generated API docs cleanly
  fs.rmSync(outDir, { recursive: true, force: true });
  fs.mkdirSync(outDir, { recursive: true });

  // Group types by namespace
  const byNs = new Map();
  for (const t of types) {
    const ns = t.primary.namespace || 'Global';
    if (!byNs.has(ns)) byNs.set(ns, []);
    byNs.get(ns).push(t);
  }

  // Write top-level API index
  const sortedNamespaces = [...byNs.keys()].sort();
  const indexLines = [
    '---',
    'title: API Reference',
    'description: Complete C# API reference generated directly from Ravia, Ravia.Bridge, Ravia.Gpu, and Ravia.Host XML documentation comments.',
    'sidebar:',
    '  label: Overview',
    '  order: 0',
    '---',
    '',
    'Browse the complete public C# API generated automatically from `Ravia`, `Ravia.Bridge`, `Ravia.Gpu`, and `Ravia.Host` XML documentation comments.',
    '',
    '## Namespaces',
    '',
    '| Namespace | Types | Description |',
    '|---|---|---|',
  ];

  const nsDescriptions = {
    Ravia: 'Core component model (`RaviaComponent`, `ComponentHost`), zero-GC `FrameArena`, `FrameBuilder`, styles, themes, controls, accessibility, and interaction.',
    'Ravia.Bridge': 'Zero-dependency NativeAOT platform capability contracts (`IClipboard`, `IFileDialog`, `ISecureStore`, `IShare`, `INotifications`, `IMenuBar`, `ITrayIcon`), lazy `RaviaBridgeServices`, and `InMemory*` test doubles.',
    'Ravia.Gpu': 'NativeAOT P/Invoke bindings to `ravia_native` (`RaviaGpuContext`, `RaviaGpuSurface`, `RaviaHeadlessRenderer`).',
    'Ravia.Host': 'Demand-driven 0% idle CPU frame loop (`RaviaApp`, `FrameLoopController`, `ComponentScene<T>`, `WindowOptions`, `HttpImageFetcher`, and pluggable desktop host contracts).',
    'Ravia.Host.MacOS': 'macOS AppKit desktop host (`MacOsDesktopHostProvider`), CoreGraphics CPU bitmap presenter (`MacOsCpuBitmapPresenter`), native view hosting (`MacOsNativeViewAdapter<TProps>`), and Apple lifecycle hooks.',
    'Ravia.Host.MacOS.Bridge': 'Lazy-loaded Apple OS bridge implementations (`MacOsFileDialog`, `MacOsNotifications`, `MacOsSecureStore`, `MacOsMenuBar`, `MacOsTrayIcon`, `MacOsBiometrics`, and more).',
    'Ravia.Host.Diagnostics': 'Live process memory (`phys_footprint`) and smoke-check diagnostics.',
  };

  for (const ns of sortedNamespaces) {
    const nsSlug = namespaceDirSlug(ns);
    const count = byNs.get(ns).length;
    const desc = nsDescriptions[ns] || `Public API types in \`${ns}\`.`;
    indexLines.push(`| [\`${ns}\`](/api/${nsSlug}/) | ${count} | ${desc} |`);
  }

  fs.writeFileSync(path.join(outDir, 'index.md'), indexLines.join('\n') + '\n');

  // Write per-namespace index and per-type pages
  let generatedCount = 1;
  for (const ns of sortedNamespaces) {
    const nsSlug = namespaceDirSlug(ns);
    const nsDir = path.join(outDir, nsSlug);
    fs.mkdirSync(nsDir, { recursive: true });

    const nsTypes = byNs.get(ns).sort((a, b) => (a.primary.name || '').localeCompare(b.primary.name || ''));
    const nsIndexLines = [
      '---',
      `title: ${quoteYaml(ns)}`,
      `description: ${quoteYaml(`API types in the ${ns} namespace.`)}`,
      'sidebar:',
      `  label: ${quoteYaml(ns)}`,
      '  order: 1',
      '---',
      '',
      nsDescriptions[ns] || `Public types in the \`${ns}\` namespace.`,
      '',
    ];

    for (const kind of ['Class', 'Struct', 'Interface', 'Enum', 'Delegate']) {
      const group = nsTypes.filter((t) => t.primary.type === kind);
      if (group.length === 0) continue;
      nsIndexLines.push(`## ${kind === 'Class' ? 'Classes' : `${kind}s`}`, '');
      nsIndexLines.push('| Type | Summary |', '|---|---|');
      for (const t of group) {
        const route = typeRouteMap.get(t.primary.uid);
        const summary = escapeTableCell(cleanText(t.primary.summary, typeRouteMap));
        nsIndexLines.push(`| [\`${t.primary.name}\`](${route}) | ${summary} |`);
      }
      nsIndexLines.push('');
    }

    fs.writeFileSync(path.join(nsDir, 'index.md'), nsIndexLines.join('\n') + '\n');
    generatedCount++;

    for (const t of nsTypes) {
      const primary = t.primary;
      const members = t.items.slice(1);
      const typeSlug = slugifyUid(primary.name || primary.uid);
      const summaryPlain = String(primary.summary || `${primary.type} ${primary.fullName || primary.name}`)
        .replace(/<xref\s+href="([^"]+)"[^>]*>(.*?)<\/xref>/gi, (_, href, inner) => inner?.trim() || shortNameFromUid(decodeURIComponent(href)))
        .replace(/<[^>]+>/g, '')
        .replace(/&lt;/g, '<')
        .replace(/&gt;/g, '>')
        .replace(/&quot;/g, '"')
        .replace(/&amp;/g, '&')
        .replace(/\s+/g, ' ')
        .trim();

      const lines = [
        '---',
        `title: ${quoteYaml(`${primary.name} (${primary.type})`)}`,
        `description: ${quoteYaml(summaryPlain)}`,
        'sidebar:',
        `  label: ${quoteYaml(primary.name)}`,
        '  hidden: true',
        '---',
        '',
        `**Namespace:** [\`${ns}\`](/api/${nsSlug}/)  `,
      ];

      if (Array.isArray(primary.assemblies) && primary.assemblies.length > 0) {
        lines.push(`**Assembly:** \`${primary.assemblies[0]}.dll\``, '');
      }

      if (primary.summary) {
        lines.push(cleanText(primary.summary, typeRouteMap), '');
      }

      if (primary.syntax?.content) {
        lines.push('```csharp', primary.syntax.content.trim(), '```', '');
      }

      if (primary.remarks) {
        lines.push('## Remarks', '', cleanText(primary.remarks, typeRouteMap), '');
      }

      if (primary.type === 'Enum') {
        const fields = members.filter((m) => m.type === 'Field');
        if (fields.length > 0) {
          lines.push('## Fields', '', '| Name | Declaration | Description |', '|---|---|---|');
          for (const f of fields) {
            const decl = f.syntax?.content ? `\`${escapeTableCell(f.syntax.content)}\`` : `\`${f.name}\``;
            lines.push(`| \`${f.name}\` | ${decl} | ${escapeTableCell(cleanText(f.summary, typeRouteMap))} |`);
          }
          lines.push('');
        }
      } else {
        const sections = [
          ['Constructors', members.filter((m) => m.type === 'Constructor')],
          ['Fields', members.filter((m) => m.type === 'Field')],
          ['Properties', members.filter((m) => m.type === 'Property')],
          ['Methods', members.filter((m) => m.type === 'Method')],
          ['Events', members.filter((m) => m.type === 'Event')],
          ['Operators', members.filter((m) => m.type === 'Operator')],
        ];

        for (const [heading, list] of sections) {
          if (list.length === 0) continue;
          lines.push(`## ${heading}`, '');
          for (const m of list) {
            const displayName = m.name || shortNameFromUid(m.uid);
            lines.push(`### \`${displayName}\``, '');
            if (m.summary) {
              lines.push(cleanText(m.summary, typeRouteMap), '');
            }
            if (m.syntax?.content) {
              lines.push('```csharp', m.syntax.content.trim(), '```', '');
            }
            if (Array.isArray(m.syntax?.parameters) && m.syntax.parameters.length > 0) {
              const documentedParams = m.syntax.parameters.filter((p) => p.description);
              if (documentedParams.length > 0) {
                lines.push('| Parameter | Description |', '|---|---|');
                for (const p of documentedParams) {
                  lines.push(`| \`${p.id}\` | ${escapeTableCell(cleanText(p.description, typeRouteMap))} |`);
                }
                lines.push('');
              }
            }
            if (m.syntax?.return?.description) {
              lines.push(`**Returns:** ${cleanText(m.syntax.return.description, typeRouteMap)}`, '');
            }
          }
        }
      }

      fs.writeFileSync(path.join(nsDir, `${typeSlug}.md`), lines.join('\n') + '\n');
      generatedCount++;
    }
  }

  console.log(`[generate-api-docs] Generated ${generatedCount} Starlight API pages across ${sortedNamespaces.length} namespaces.`);
}

main();
