#!/usr/bin/env node
// Serves the published .NET 11 WebAssembly bundle for Ravia.Samples.M7d.Web.Browser
// with COOP/COEP headers and proper .wasm/.mjs/.wgsl MIME types.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../..');
const port = Number(process.env.PORT || 8090);

const publishWwwroot = path.resolve(__dirname, 'bin/Release/net11.0/publish/wwwroot');
const debugWwwroot = path.resolve(__dirname, 'bin/Debug/net11.0/wwwroot');
const sourceWwwroot = path.resolve(__dirname, 'wwwroot');
const webAssets = path.resolve(repoRoot, 'src/Ravia.Web/wwwroot');
const webGpuAssets = path.resolve(repoRoot, 'src/Ravia.WebGpu/wwwroot');

const rootDir = fs.existsSync(path.join(publishWwwroot, '_framework/dotnet.js'))
    ? publishWwwroot
    : debugWwwroot;

if (!fs.existsSync(path.join(rootDir, '_framework/dotnet.js'))) {
    console.error('WASM bundle not found. Run: dotnet publish -c Release samples/Ravia.Samples.M7d.Web.Browser/Ravia.Samples.M7d.Web.Browser.csproj');
    process.exit(1);
}

const mimeTypes = {
    '.html': 'text/html; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.mjs': 'text/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.wgsl': 'text/plain; charset=utf-8',
    '.wasm': 'application/wasm',
    '.json': 'application/json; charset=utf-8',
    '.dat': 'application/octet-stream',
    '.pdb': 'application/octet-stream',
    '.blat': 'application/octet-stream',
};

function safeResolve(baseDir, relPath) {
    let decoded;
    try {
        decoded = decodeURIComponent(relPath);
    } catch {
        return null;
    }
    const candidate = path.resolve(baseDir, '.' + (decoded.startsWith('/') ? decoded : '/' + decoded));
    if (candidate !== baseDir && !candidate.startsWith(baseDir + path.sep)) {
        return null;
    }
    return candidate;
}

function resolveFile(urlPath) {
    const clean = urlPath.split('?')[0];
    const rel = clean === '/' ? '/index.html' : clean;

    const primary = safeResolve(rootDir, rel);
    if (primary && fs.existsSync(primary) && !fs.statSync(primary).isDirectory()) {
        return primary;
    }

    if (rel.startsWith('/_content/Ravia.Web/')) {
        const f = safeResolve(webAssets, rel.slice('/_content/Ravia.Web/'.length));
        if (f && fs.existsSync(f)) return f;
    }
    if (rel.startsWith('/_content/Ravia.WebGpu/')) {
        const f = safeResolve(webGpuAssets, rel.slice('/_content/Ravia.WebGpu/'.length));
        if (f && fs.existsSync(f)) return f;
    }

    const fallback = safeResolve(sourceWwwroot, rel);
    if (fallback && fs.existsSync(fallback) && !fs.statSync(fallback).isDirectory()) {
        return fallback;
    }
    return null;
}

const server = http.createServer((req, res) => {
    const filePath = resolveFile(req.url || '/');
    if (!filePath) {
        res.writeHead(404);
        res.end('Not Found');
        return;
    }
    const ext = path.extname(filePath).toLowerCase();
    res.writeHead(200, {
        'Content-Type': mimeTypes[ext] || 'application/octet-stream',
        'Cross-Origin-Opener-Policy': 'same-origin',
        'Cross-Origin-Embedder-Policy': 'credentialless',
    });
    fs.createReadStream(filePath).pipe(res);
});

server.listen(port, '127.0.0.1', () => {
    console.log(`Ravia .NET 11 WASM Showcase serving ${path.relative(repoRoot, rootDir)} at http://127.0.0.1:${port}`);
});
