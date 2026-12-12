#!/usr/bin/env node
// Minimal zero-dependency static dev server for the Ravia.Samples.M7d.Web dual showcase.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../..');
const port = Number(process.env.PORT || 8089);

const mimeTypes = {
    '.html': 'text/html; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.mjs': 'text/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.wgsl': 'text/plain; charset=utf-8',
    '.wasm': 'application/wasm',
    '.json': 'application/json; charset=utf-8',
};

const sampleWwwroot = path.resolve(__dirname, 'wwwroot');
const webWwwroot = path.resolve(repoRoot, 'src/Ravia.Web/wwwroot');
const webGpuWwwroot = path.resolve(repoRoot, 'src/Ravia.WebGpu/wwwroot');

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
    if (clean === '/' || clean === '/index.html') {
        return path.join(sampleWwwroot, 'index.html');
    }
    if (clean.startsWith('/ravia-web/')) {
        return safeResolve(webWwwroot, clean.slice('/ravia-web/'.length));
    }
    if (clean.startsWith('/ravia-webgpu/')) {
        return safeResolve(webGpuWwwroot, clean.slice('/ravia-webgpu/'.length));
    }
    return safeResolve(sampleWwwroot, clean.replace(/^\/+/, ''));
}

const server = http.createServer((req, res) => {
    const filePath = resolveFile(req.url || '/');
    if (!filePath) {
        res.writeHead(403);
        res.end('Forbidden');
        return;
    }
    if (!fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
        res.writeHead(404);
        res.end('Not Found');
        return;
    }
    const ext = path.extname(filePath).toLowerCase();
    res.writeHead(200, {
        'Content-Type': mimeTypes[ext] || 'application/octet-stream',
        'Cross-Origin-Opener-Policy': 'same-origin',
        'Cross-Origin-Embedder-Policy': 'require-corp',
    });
    fs.createReadStream(filePath).pipe(res);
});

server.listen(port, '127.0.0.1', () => {
    console.log(`Ravia M7d.Web Dual Showcase listening at http://127.0.0.1:${port}`);
});
