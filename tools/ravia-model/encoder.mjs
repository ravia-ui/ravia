// Runs the Basis Universal encoder on one PNG or JPEG. Also the entry point of the worker threads.
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import { isMainThread, parentPort } from 'node:worker_threads';
import { VENDOR } from './fetch.mjs';

let ready;

/** Loads the encoder once per thread. */
export function basis() {
  ready ??= (async () => {
    const create = createRequire(import.meta.url)(fileURLToPath(new URL('basis_encoder.cjs', VENDOR)));
    const module = await create({ wasmBinary: readFileSync(new URL('basis_encoder.wasm', VENDOR)), print: () => {}, printErr: () => {} });
    module.initializeBasis();
    return module;
  })();
  return ready;
}

/** UASTC with Zstandard and a full mip chain. `role` is `srgb`, `linear` or `normal`. */
export async function encode({ bytes, jpeg, width, height, role }) {
  const module = await basis();
  const encoder = new module.BasisEncoder();
  try {
    const type = module.ldr_image_type[jpeg ? 'cJPGImage' : 'cPNGImage'];
    if (!encoder.setSliceSourceImage(0, bytes, 0, 0, type.value ?? type)) throw new Error('the encoder cannot read the image');
    const srgb = role === 'srgb';
    encoder.setUASTC(true);
    encoder.setPackUASTCFlags(2); // the library's default level
    encoder.setCreateKTX2File(true);
    encoder.setKTX2UASTCSupercompression(true);
    encoder.setKTX2AndBasisSRGBTransferFunc(srgb);
    encoder.setPerceptual(srgb);
    encoder.setMipGen(true);
    encoder.setMipSRGB(srgb);
    encoder.setMipRenormalize(role === 'normal');
    // 16 bytes per 4x4 block, a third more for the levels, and room for headers and blocks that do not compress.
    const out = new Uint8Array(Math.ceil(width / 4) * Math.ceil(height / 4) * 24 + 65536);
    const length = encoder.encode(out);
    if (!length) throw new Error('the encoder cannot convert the image');
    return out.slice(0, length);
  } finally {
    encoder.delete();
  }
}

if (!isMainThread && parentPort) {
  parentPort.on('message', async job => {
    try {
      const result = await encode(job);
      parentPort.postMessage({ result }, [result.buffer]);
    } catch (error) {
      parentPort.postMessage({ error: String(error?.message ?? error) });
    }
  });
}
