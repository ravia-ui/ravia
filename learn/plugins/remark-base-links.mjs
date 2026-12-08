/**
 * Remark plugin that prepends Astro's configured `base` path (e.g. "/ravia") to
 * root-relative Markdown links (`[Guide](/overview/)`, `[API](/api/ravia/)`) so
 * documentation and generated DocFX API references resolve cleanly under a
 * GitHub Pages repository subpath while keeping authored links base-agnostic.
 */
export function remarkBaseLinks(basePath) {
  const normalizedBase = normalizeBase(basePath);
  return (tree) => {
    if (!normalizedBase) {
      return;
    }

    rewriteUrls(tree, normalizedBase);
  };
}

function normalizeBase(basePath) {
  if (!basePath || basePath === '/') {
    return '';
  }

  const trimmed = String(basePath).replace(/\/+$/, '');
  return trimmed.startsWith('/') ? trimmed : `/${trimmed}`;
}

function rewriteUrls(node, base) {
  if (!node) {
    return;
  }

  if ((node.type === 'link' || node.type === 'definition') && typeof node.url === 'string') {
    const url = node.url;
    if (
      url.startsWith('/') &&
      !url.startsWith('//') &&
      url !== base &&
      !url.startsWith(`${base}/`) &&
      !url.startsWith(`${base}#`) &&
      !url.startsWith(`${base}?`)
    ) {
      node.url = `${base}${url}`;
    }
  }

  if (Array.isArray(node.children)) {
    for (let i = 0; i < node.children.length; i++) {
      rewriteUrls(node.children[i], base);
    }
  }
}
