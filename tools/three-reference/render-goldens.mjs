// Dev-only: renders the Ravia.Three golden scenes with three.js r186 in headless Chrome
// (WebGPU, no fallback) and writes PNGs + manifest.json next to scenes.json.
// Usage: node render-goldens.mjs [--only name,name] [--chrome /path/to/chrome] [--out dir]
//        node render-goldens.mjs --loader | --gallery [--out dir]
// (--only merges into manifest.json; --out writes the PNGs to another folder and leaves manifest.json alone, for
// self-comparisons such as the plan m10b F2b two-run threshold check).
import http from 'node:http';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer-core';
import { parseOptions } from './options.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.resolve(here, '../..');
const outDir = path.join(repo, 'tests/Ravia.Three.Tests/Goldens/three-r186');
const options = parseOptions(process.argv.slice(2));
const only = options.only?.split(',');
const { loader = false, gallery = false } = options;
const pngDir = options.out ? path.resolve(options.out) : outDir;
const chromePath = options.chrome ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';

const file = JSON.parse(fs.readFileSync(path.join(outDir, 'scenes.json'), 'utf8'));
// Schema 2 and 3: every scene receives the file-level texture dictionary (golden.js loads only the ones it references).
const scenes = loader || gallery ? [] : file.scenes.filter((s) => !only || only.includes(s.name)).map((s) => ({ ...s, textures: file.textures ?? {} }));

if (only && scenes.length !== new Set(only).size) throw new Error('Unrecognized scene in --only');
const types = { '.hdr': 'application/octet-stream', '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.json': 'application/json', '.png': 'image/png' };
const server = http.createServer((req, res) => {
  // /goldens/<path> serves the goldens folder (schema-2 scene textures); everything else the harness folder.
  const pathname = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  if ((loader || gallery) && pathname === '/favicon.ico') { res.writeHead(204); res.end(); return; }
  if (pathname === '/goldens/textures/studio.hdr') {
    const p = path.join(repo, 'assets/fixtures/environments/studio.hdr');
    if (!fs.existsSync(p)) { res.writeHead(404); res.end(); return; }
    res.writeHead(200, { 'content-type': 'application/octet-stream' });
    fs.createReadStream(p).pipe(res);
    return;
  }
  const root = pathname.startsWith('/goldens/') ? outDir : here;
  const p = path.join(root, root === outDir ? pathname.slice('/goldens/'.length) : pathname);
  if (!p.startsWith(root) || !fs.existsSync(p) || fs.statSync(p).isDirectory()) { res.writeHead(404); res.end(); return; }
  res.writeHead(200, { 'content-type': types[path.extname(p)] ?? 'application/octet-stream' });
  fs.createReadStream(p).pipe(res);
});
await new Promise((r) => server.listen(0, '127.0.0.1', r));
const port = server.address().port;

const crcTable = new Uint32Array(256).map((_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});
const crc32 = (buf) => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
function chunk(type, data) {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type, 'ascii'), data]);
  const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
function encodePng(w, h, rgba) {
  const raw = Buffer.alloc((w * 4 + 1) * h);
  for (let y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; rgba.copy(raw, y * (w * 4 + 1) + 1, y * w * 4, (y + 1) * w * 4); }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 6;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr),
    chunk('IDAT', zlib.deflateSync(raw, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

const browser = await puppeteer.launch({
  executablePath: chromePath,
  headless: true,
  args: ['--enable-unsafe-webgpu', '--enable-features=Vulkan,WebGPU', '--use-angle=metal', '--force-color-profile=srgb', '--no-first-run'],
});
const manifest = { three: '0.186.0', chrome: await browser.version(), generated: new Date().toISOString(), scenes: {} };
let failed = false;
try {
  const page = await browser.newPage();
  page.on('console', (m) => console.log(`[page] ${m.text()}`));
  page.on('pageerror', (e) => console.error(`[page error] ${e.message}`));
  if (loader || gallery) page.on('response', r => {
    if (r.status() >= 400) throw new Error('Failed loader resource ' + r.url());
  });
  await page.goto(`http://127.0.0.1:${port}/golden-page/index.html`);
  await page.waitForFunction('window.goldenReady === true', { timeout: 30000 });
  if (loader) {
    const fixtureDir = path.join(repo, 'assets/fixtures/models/gltf');
    const dir = path.join(repo, 'tests/Ravia.Three.Tests/Loaders');
    const inputs = {};
    for (const name of ['scene.gltf', 'scene.glb', 'quantized.glb', 'meshopt.glb', 'bindings.glb', 'Fox.glb']) {
      inputs[name] = fs.readFileSync(path.join(fixtureDir, name)).toString('base64');
    }
    const expected = await page.evaluate(async data => {
      const { inspectFixtures } = await import('/golden-page/loaders/fixtures.js');
      return inspectFixtures(data);
    }, inputs);
    const { pixels, ...info } = await page.evaluate(async bytes => {
      const { renderImported } = await import('/golden-page/loaders/scene.js');
      return renderImported(bytes);
    }, inputs['scene.glb']);
    const rgba = Buffer.from(pixels, 'base64');
    if (info.revision !== '186' || info.size !== 512 || rgba.length !== 512 * 512 * 4 ||
        !rgba.some((v, i) => i % 4 !== 3 && v > 0)) throw new Error('Invalid imported golden');
    const gold = path.join(dir, 'Goldens');
    fs.mkdirSync(gold, { recursive: true });
    const json = (target, value) => fs.writeFileSync(target, JSON.stringify(value, null, 2) + '\n');
    json(path.join(fixtureDir, 'expected.json'), expected);
    json(path.join(gold, 'scene.json'), { ...info, chrome: manifest.chrome, renderer: 'webgpu' });
    fs.writeFileSync(path.join(gold, 'scene.png'), encodePng(info.size, info.size, rgba));
    console.log('ok   imported scene', info);
  }
  if (gallery) {
    // The models of the gallery page. Usually next to views.json, or in --out for a comparison of two runs.
    const gold = path.join(repo, 'tests/Ravia.Samples.M10.Tests/Loaders/Goldens/gallery');
    const { models, ...setup } = JSON.parse(fs.readFileSync(path.join(gold, 'views.json'), 'utf8'));
    const target = options.out ? pngDir : gold;
    fs.mkdirSync(target, { recursive: true });
    const info = { three: manifest.three, chrome: manifest.chrome, models: {} };
    for (const [name, view] of Object.entries(models)) {
      const bytes = fs.readFileSync(path.join(repo, 'samples/Ravia.Samples.M10.Shared', view.file));
      // Ravia derives tangents and does not draw those of a file. With derivedTangents three.js does not see them either.
      const shown = Buffer.from(bytes);
      const json = shown.subarray(20, 20 + shown.readUInt32LE(12));
      if (view.derivedTangents) json.write(json.toString('latin1').replaceAll('"TANGENT"', '"_ANGENT"'), 'latin1');
      const { pixels, revision, ...result } = await page.evaluate(async (data, one, all) => {
        const { renderModel } = await import('/golden-page/loaders/gallery.js');
        return renderModel(data, one, all);
      }, shown.toString('base64'), view, setup);
      const rgba = Buffer.from(pixels, 'base64');
      if (revision !== '186' || rgba.length !== setup.size ** 2 * 4 || !rgba.some((v, i) => i % 4 !== 3 && v > 0)) throw new Error(`Invalid image of ${name}`);
      fs.writeFileSync(path.join(target, `${name}.png`), encodePng(setup.size, setup.size, rgba));
      info.models[name] = { sha256: createHash('sha256').update(bytes).digest('hex'), ...result };
      console.log(`ok   ${name}`, JSON.stringify(result));
    }
    fs.writeFileSync(path.join(target, 'reference.json'), JSON.stringify(info, null, 2) + '\n');
  }
  for (const scene of scenes) {
    try {
      const r = await page.evaluate((d) => window.renderScene(d), scene);
      const rgba = Buffer.from(r.pixels, 'base64');
      fs.mkdirSync(pngDir, { recursive: true });
      fs.writeFileSync(path.join(pngDir, `${scene.name}.png`), encodePng(r.width, r.height, rgba));
      manifest.scenes[scene.name] = { renderer: scene.renderer ?? 'webgpu', size: [r.width, r.height], adapter: r.adapterInfo };
      console.log(`ok   ${scene.name} ${r.width}x${r.height} ${JSON.stringify(r.adapterInfo)}`);
    } catch (e) {
      failed = true;
      console.error(`FAIL ${scene.name}: ${e.message}`);
    }
  }
} finally {
  await browser.close();
  server.close();
}
if (loader || gallery) process.exit(0);
const manifestPath = path.join(outDir, 'manifest.json');
// --out is a scratch render: manifest.json describes the committed goldens only.
if (pngDir === outDir && !only) {
  fs.writeFileSync(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);
} else if (pngDir === outDir && fs.existsSync(manifestPath)) {
  // --only: merge the re-rendered scenes into the existing manifest (recording the Chrome that rendered them when it
  // differs from the manifest's).
  const existing = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));
  for (const [name, entry] of Object.entries(manifest.scenes)) {
    existing.scenes[name] = existing.chrome === manifest.chrome ? entry : { ...entry, chrome: manifest.chrome };
  }
  fs.writeFileSync(manifestPath, `${JSON.stringify(existing, null, 2)}\n`);
}
process.exit(failed ? 1 : 0);
