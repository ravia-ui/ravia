// The parts of the KTX 2.0 container that this tool needs: read the level index and drop the largest levels.
import { ModelError, align } from './gltf.mjs';

const IDENTIFIER = Buffer.from([0xab, 0x4b, 0x54, 0x58, 0x20, 0x32, 0x30, 0xbb, 0x0d, 0x0a, 0x1a, 0x0a]);
const HEADER = 80;
const ENTRY = 24;

export const isKtx2 = bytes => bytes.length >= HEADER && bytes.subarray(0, 12).equals(IDENTIFIER);
export const fullLevels = (width, height) => 32 - Math.clz32(Math.max(width, height));

/**
 * Reads the header, the descriptors and the levels, largest level first. A level count of 0 asks the reader to make the
 * smaller levels: one is stored. `endpoints` and `selectors` are the sizes of the tables of an ETC1S file.
 */
export function readKtx2(bytes) {
  if (!isKtx2(bytes)) throw new ModelError('the encoder returned something other than KTX2');
  const u32 = at => bytes.readUInt32LE(at);
  const u64 = at => Number(bytes.readBigUInt64LE(at));
  const count = Math.max(1, u32(40));
  if (count > 32 || bytes.length < HEADER + count * ENTRY) throw new ModelError('a KTX2 image is damaged');
  const levels = [];
  for (let i = 0; i < count; i++) {
    const at = HEADER + i * ENTRY;
    const offset = u64(at);
    const length = u64(at + 8);
    if (!length || offset + length > bytes.length) throw new ModelError('a KTX2 image is damaged');
    levels.push({ bytes: bytes.subarray(offset, offset + length), uncompressed: u64(at + 16) });
  }
  const tables = u32(44) === 1 ? bytes.subarray(u64(64), u64(64) + 4) : [];
  return {
    vkFormat: u32(12),
    width: u32(20),
    height: u32(24),
    scheme: u32(44),
    srgb: bytes[u32(48) + 14] === 2,
    dfd: bytes.subarray(u32(48), u32(48) + u32(52)),
    kvd: bytes.subarray(u32(56), u32(56) + u32(60)),
    endpoints: tables.length === 4 ? tables.readUInt16LE(0) : 0,
    selectors: tables.length === 4 ? tables.readUInt16LE(2) : 0,
    levels,
  };
}

/** How many of the largest levels to drop so that no side is above `max`. Both sides must stay at least one block (4). */
export function levelsToDrop(width, height, max) {
  let drop = 0;
  while (Math.max(width, height) >> drop > max && Math.min(width, height) >> (drop + 1) >= 4) drop++;
  return drop;
}

/** The same file without its `drop` largest levels. What is left is again a complete chain. */
export function dropLevels(bytes, drop) {
  if (drop === 0) return bytes;
  const file = readKtx2(bytes);
  if (file.scheme !== 2) throw new ModelError('the encoder returned a KTX2 file without Zstandard');
  const levels = file.levels.slice(drop);
  const dfdAt = HEADER + levels.length * ENTRY;
  const kvdAt = align(dfdAt + file.dfd.length);
  let at = file.kvd.length ? kvdAt + file.kvd.length : dfdAt + file.dfd.length;
  // Smallest level first, as the format asks. Zstandard data needs no alignment.
  const offsets = [];
  for (let i = levels.length - 1; i >= 0; i--) {
    offsets[i] = at;
    at += levels[i].bytes.length;
  }
  const out = Buffer.alloc(at);
  bytes.copy(out, 0, 0, HEADER);
  out.writeUInt32LE(file.width >> drop, 20);
  out.writeUInt32LE(file.height >> drop, 24);
  out.writeUInt32LE(levels.length, 40);
  out.writeUInt32LE(dfdAt, 48);
  out.writeUInt32LE(file.kvd.length ? kvdAt : 0, 56);
  levels.forEach((level, i) => {
    const entry = HEADER + i * ENTRY;
    out.writeBigUInt64LE(BigInt(offsets[i]), entry);
    out.writeBigUInt64LE(BigInt(level.bytes.length), entry + 8);
    out.writeBigUInt64LE(BigInt(level.uncompressed), entry + 16);
    level.bytes.copy(out, offsets[i]);
  });
  file.dfd.copy(out, dfdAt);
  if (file.kvd.length) file.kvd.copy(out, kvdAt);
  return out;
}

/** Checks a finished file: UASTC in Zstandard, a complete chain, block-sized sides and the expected colour space. */
export function checkKtx2(bytes, width, height, srgb) {
  const file = readKtx2(bytes);
  const chain = file.levels.every((level, i) => level.uncompressed === Math.ceil(Math.max(1, width >> i) / 4) * Math.ceil(Math.max(1, height >> i) / 4) * 16);
  if (file.vkFormat !== 0 || file.scheme !== 2 || file.width !== width || file.height !== height || file.srgb !== srgb || file.levels.length !== fullLevels(width, height) || !chain) {
    throw new ModelError('the encoder returned an unexpected KTX2 file');
  }
}
