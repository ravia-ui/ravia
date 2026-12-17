import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';

const MIME_TYPES = {
    '.html': 'text/html; charset=utf-8',
    '.htm': 'text/html; charset=utf-8',
    '.js': 'application/javascript; charset=utf-8',
    '.mjs': 'application/javascript; charset=utf-8',
    '.cjs': 'application/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.json': 'application/json; charset=utf-8',
    '.webmanifest': 'application/manifest+json; charset=utf-8',
    '.wasm': 'application/wasm',
    '.wgsl': 'text/plain; charset=utf-8',
    '.svg': 'image/svg+xml',
    '.png': 'image/png',
    '.jpg': 'image/jpeg',
    '.jpeg': 'image/jpeg',
    '.webp': 'image/webp',
    '.ico': 'image/x-icon',
    '.woff2': 'font/woff2',
    '.woff': 'font/woff',
    '.ttf': 'font/ttf',
    '.otf': 'font/otf',
    '.txt': 'text/plain; charset=utf-8',
    '.dat': 'application/octet-stream',
    '.blat': 'application/octet-stream',
    '.dll': 'application/octet-stream',
    '.pdb': 'application/octet-stream',
};

/**
 * Parses Cloudflare/Netlify-style `_headers` file into ordered rule blocks
 * applied cumulatively top-to-bottom.
 */
export function parseHeadersFile(content) {
    const rules = [];
    let current = null;

    for (const rawLine of content.split(/\r?\n/)) {
        const trimmed = rawLine.trim();
        if (!trimmed || trimmed.startsWith('#')) continue;

        if (!/^\s/.test(rawLine)) {
            current = { pattern: trimmed, headers: [] };
            rules.push(current);
        } else if (current) {
            const sep = trimmed.indexOf(':');
            if (sep > 0) {
                const name = trimmed.slice(0, sep).trim();
                const value = trimmed.slice(sep + 1).trim();
                if (name) {
                    current.headers.push([name, value]);
                }
            }
        }
    }

    return rules;
}

function matchesHeaderPattern(pattern, requestPath) {
    if (pattern === '/*' || pattern === '*') return true;
    if (pattern === requestPath) return true;
    if (pattern.endsWith('/*')) {
        const prefix = pattern.slice(0, -1); // keep trailing '/'
        return requestPath.startsWith(prefix);
    }
    if (pattern.includes('*')) {
        const escaped = pattern.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*');
        return new RegExp(`^${escaped}$`).test(requestPath);
    }
    return false;
}

/**
 * Computes cumulative headers matching `requestPath` (and optional `effectivePath`
 * such as `/index.html` for SPA fallback routes).
 */
export function resolveHeadersForPath(rules, requestPath, effectivePath = requestPath) {
    const merged = new Map();
    const applyFor = (targetPath) => {
        for (const rule of rules) {
            if (!matchesHeaderPattern(rule.pattern, targetPath)) continue;
            for (const [name, value] of rule.headers) {
                merged.set(name.toLowerCase(), [name, value]);
            }
        }
    };

    applyFor(requestPath);
    if (effectivePath !== requestPath) {
        applyFor(effectivePath);
    }

    const out = {};
    for (const [name, value] of merged.values()) {
        out[name] = value;
    }
    return out;
}

function isStrictAssetPath(pathname) {
    if (pathname.startsWith('/_framework/') || pathname.startsWith('/_content/')) {
        return true;
    }
    const base = path.posix.basename(pathname);
    return base.includes('.');
}

function resolveSafeFile(distRoot, urlPathname) {
    let decoded;
    try {
        decoded = decodeURIComponent(urlPathname);
    } catch {
        return null;
    }
    if (decoded.includes('\0')) {
        return null;
    }
    const normalized = path.posix.normalize(decoded);
    const rel = normalized.replace(/^\/+/, '');
    const candidate = path.resolve(distRoot, rel);
    const rootWithSep = distRoot.endsWith(path.sep) ? distRoot : `${distRoot}${path.sep}`;
    if (candidate !== distRoot && !candidate.startsWith(rootWithSep)) {
        return null;
    }
    return candidate;
}

/**
 * Starts a loopback static HTTP server over a `ravia package web` dist directory:
 * - Applies `_headers` rules cumulatively (`/*` + specific + `/index.html` on SPA fallback)
 * - Serves precompressed `.br` / `.gz` sidecars when present and accepted (falling back cleanly for < 256 B files)
 * - Serves `index.html` for non-asset SPA routes while returning strict 404 for missing `/_framework/*` or `/_content/*`
 */
export async function startStaticDistServer(distDir) {
    const distRoot = path.resolve(distDir);
    const headersPath = path.join(distRoot, '_headers');
    const headerRules = fs.existsSync(headersPath)
        ? parseHeadersFile(fs.readFileSync(headersPath, 'utf8'))
        : [];

    const server = http.createServer((req, res) => {
        if (req.method !== 'GET' && req.method !== 'HEAD') {
            res.writeHead(405, { 'Content-Type': 'text/plain; charset=utf-8' });
            res.end('Method Not Allowed');
            return;
        }

        let pathname = '/';
        try {
            pathname = new URL(req.url || '/', 'http://127.0.0.1').pathname;
        } catch {
            res.writeHead(400, { 'Content-Type': 'text/plain; charset=utf-8' });
            res.end('Bad Request');
            return;
        }

        let targetPath = pathname === '/' ? '/index.html' : pathname;
        let filePath = resolveSafeFile(distRoot, targetPath);
        if (!filePath) {
            res.writeHead(403, { 'Content-Type': 'text/plain; charset=utf-8' });
            res.end('Forbidden');
            return;
        }

        let isSpaFallback = false;
        if (!fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
            if (isStrictAssetPath(pathname)) {
                res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
                res.end(`Not Found: ${pathname}`);
                return;
            }
            const indexFile = path.join(distRoot, 'index.html');
            if (!fs.existsSync(indexFile)) {
                res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
                res.end('Missing index.html');
                return;
            }
            filePath = indexFile;
            targetPath = '/index.html';
            isSpaFallback = true;
        }

        const ext = path.extname(filePath).toLowerCase();
        const contentType = MIME_TYPES[ext] || 'application/octet-stream';
        const headers = {
            ...resolveHeadersForPath(headerRules, pathname, isSpaFallback ? '/index.html' : targetPath),
            'Content-Type': contentType,
        };

        const acceptEncoding = String(req.headers['accept-encoding'] || '').toLowerCase();
        let diskPath = filePath;
        if (acceptEncoding.includes('br') && fs.existsSync(`${filePath}.br`)) {
            diskPath = `${filePath}.br`;
            headers['Content-Encoding'] = 'br';
            headers.Vary = 'Accept-Encoding';
        } else if (acceptEncoding.includes('gzip') && fs.existsSync(`${filePath}.gz`)) {
            diskPath = `${filePath}.gz`;
            headers['Content-Encoding'] = 'gzip';
            headers.Vary = 'Accept-Encoding';
        }

        const stat = fs.statSync(diskPath);
        headers['Content-Length'] = String(stat.size);

        res.writeHead(200, headers);
        if (req.method === 'HEAD') {
            res.end();
            return;
        }
        fs.createReadStream(diskPath).pipe(res);
    });

    await new Promise((resolve, reject) => {
        server.once('error', reject);
        server.listen(0, '127.0.0.1', () => {
            server.removeListener('error', reject);
            resolve();
        });
    });

    const address = server.address();
    const port = typeof address === 'object' && address ? address.port : 0;
    const url = `http://127.0.0.1:${port}`;

    return {
        url,
        port,
        stop: () =>
            new Promise((resolve) => {
                server.close(() => resolve());
                server.closeAllConnections?.();
            }),
    };
}
