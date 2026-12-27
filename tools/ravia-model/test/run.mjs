// Starts the tool on models in a temporary folder. Shared by the test files.
import { execFile } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { availableParallelism, tmpdir } from 'node:os';
import path from 'node:path';
import { after, before } from 'node:test';
import { fileURLToPath } from 'node:url';
import { unpack } from '../geometry.mjs';
import { split } from '../gltf.mjs';
import { glb } from './models.mjs';

export const TOOL = fileURLToPath(new URL('../convert.mjs', import.meta.url));
export let root;
before(() => { root = mkdtempSync(path.join(tmpdir(), 'ravia-model-test-')); });
after(() => rmSync(root, { recursive: true, force: true }));

let folders = 0;
export function folder() {
  const dir = path.join(root, String(folders++));
  mkdirSync(dir);
  return dir;
}

// A test may ask for many runs at once. Only a few start together, so that a small machine can run the tests too.
let free = Math.min(8, Math.max(2, availableParallelism() >> 1));
const waiting = [];

export async function run(args) {
  if (free > 0) free--;
  else await new Promise(resolve => waiting.push(resolve));
  try {
    return await new Promise(resolve => execFile(process.execPath, [TOOL, ...args], (error, stdout, stderr) => resolve({ code: error?.code ?? 0, stdout, stderr })));
  } finally {
    const next = waiting.shift();
    if (next) next();
    else free++;
  }
}

/** Converts one model in memory and returns the parsed output. */
export async function convert(model, args = []) {
  const dir = folder();
  const source = path.join(dir, 'in.glb');
  const output = path.join(dir, 'out.glb');
  writeFileSync(source, Buffer.isBuffer(model) ? model : glb(model));
  const result = await run([source, output, ...args]);
  if (result.code) return result;
  const bytes = readFileSync(output);
  const { text, bin } = split(bytes);
  return { ...result, bytes, bin, json: JSON.parse(text) };
}

/** Runs the list mode over `jobs` in `dir`. */
export async function buildList(dir, jobs) {
  writeFileSync(path.join(dir, 'models.list'), jobs.map(job => `${[job.source, job.logicalName, job.link ?? '', job.maxTextureSize ?? '', job.textures ?? ''].join('\t')}\n`).join(''));
  return run(['--list', path.join(dir, 'models.list'), '--project', dir, '--output', path.join(dir, 'obj')]);
}

export const view = (out, i) => {
  const v = out.json.bufferViews[i];
  return out.bin.subarray(v.byteOffset, v.byteOffset + v.byteLength);
};
export const decoded = async (out, i) => (out.json.bufferViews[i].extensions?.EXT_meshopt_compression ? unpack(out.json.bufferViews[i], out.bin) : view(out, i));
export const ktx2Of = (out, texture) => view(out, out.json.images[out.json.textures[texture].extensions.KHR_texture_basisu.source].bufferView);
