// Downloads the Basis Universal encoder at the commit that the native transcoder is pinned to, and checks its hashes.
import { createHash } from 'node:crypto';
import { realpathSync } from 'node:fs';
import { mkdir, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const COMMIT = '9bebe16726b3a61c8c213eeee3b7cffb462ef34e'; // v2_50, native/ravia_three/third_party/basisu/MANIFEST.md
const BASE = `https://raw.githubusercontent.com/BinomialLLC/basis_universal/${COMMIT}/webgl/encoder/build/`;

/** Name, local name, size and SHA-256 of every file. The script is CommonJS, which Node tells by `.cjs` in this folder. */
export const FILES = [
  ['basis_encoder.js', 'basis_encoder.cjs', 103878, 'd225ce1e7012609bcfbe338351c8778d95eb1c19d404314d513b2b2df94a6ffb'],
  ['basis_encoder.wasm', 'basis_encoder.wasm', 3287321, '48d4e39ccaa1e290a17d00c13b353a728227bb439108d5e6c944fe6ab80552db'],
];

export const VENDOR = new URL('./vendor/', import.meta.url);

const matches = (bytes, sha) => createHash('sha256').update(bytes).digest('hex') === sha;

async function main() {
  await mkdir(VENDOR, { recursive: true });
  for (const [name, local, size, sha] of FILES) {
    const target = new URL(local, VENDOR);
    const present = await readFile(target).catch(() => null);
    if (present && matches(present, sha)) {
      console.log(`${name}: present`);
      continue;
    }
    const response = await fetch(BASE + name);
    if (!response.ok) throw new Error(`${name}: HTTP ${response.status}`);
    const bytes = Buffer.from(await response.arrayBuffer());
    if (bytes.length !== size || !matches(bytes, sha)) throw new Error(`${name}: size or SHA-256 differs from the pinned file`);
    const partial = new URL(`${local}.${process.pid}.tmp`, VENDOR);
    try {
      await writeFile(partial, bytes);
      await rename(partial, target);
    } finally {
      await rm(partial, { force: true });
    }
    console.log(`${name}: downloaded, ${size} bytes`);
  }
}

if (process.argv[1] && realpathSync(process.argv[1]) === fileURLToPath(import.meta.url)) await main();
