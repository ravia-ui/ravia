// Recognizes image files by their first bytes, and checks what Ravia's reader checks before it decodes one.
import { ModelError } from './gltf.mjs';
import { isKtx2 } from './ktx2.mjs';

/** Signature, length and name of the first chunk: the reader wants the header first. */
const PNG = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82]);
const isPng = bytes => bytes.length >= 33 && bytes.subarray(0, 16).equals(PNG);
const isJpeg = bytes => bytes.length >= 4 && bytes.readUInt16BE(0) === 0xffd8;

/** Where the frame header of a JPEG starts, or -1. Every header before it must be whole, as the reader asks (validate.rs). */
function frame(bytes) {
  let at = 2;
  for (let markers = 0; markers < 4096; markers++) {
    while (bytes[at] === 0xff && bytes[at + 1] === 0xff) at++;
    if (at + 4 > bytes.length || bytes[at] !== 0xff) return -1;
    const marker = bytes[at + 1];
    const end = at + 2 + bytes.readUInt16BE(at + 2);
    // Markers without a length, the end and the pixels cannot come before the frame.
    if (end < at + 4 || end > bytes.length || marker < 0x02 || (marker >= 0xd0 && marker <= 0xda)) return -1;
    if (marker >= 0xc0 && marker <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(marker)) return end >= at + 10 && bytes[at + 9] > 0 && end === at + 10 + 3 * bytes[at + 9] ? at : -1;
    if (marker === 0xc8 || marker === 0xcc || marker === 0xdc || marker === 0xde || marker === 0xdf) return -1;
    at = end;
  }
  return -1;
}

/** Size of a PNG or JPEG, or null for any other format. */
export function imageSize(bytes) {
  if (isPng(bytes)) return { width: bytes.readUInt32BE(16), height: bytes.readUInt32BE(20), jpeg: false };
  const at = isJpeg(bytes) ? frame(bytes) : -1;
  return at < 0 ? null : { width: bytes.readUInt16BE(at + 7), height: bytes.readUInt16BE(at + 5), jpeg: true };
}

/** Unpacked rows of a PNG with their filter bytes (image_rows.rs): one pass, or seven for an interlaced one. */
function rowBytes(bytes, width, height) {
  const bits = bytes[24] * ({ 2: 3, 4: 2, 6: 4 }[bytes[25]] ?? 1);
  const passes = bytes[28] ? [[0, 0, 8, 8], [4, 0, 8, 8], [0, 4, 4, 8], [2, 0, 4, 4], [0, 2, 2, 4], [1, 0, 2, 2], [0, 1, 1, 2]] : [[0, 0, 1, 1]];
  let sum = 0;
  for (const [x, y, dx, dy] of passes) {
    if (x < width && y < height) sum += Math.ceil((height - y) / dy) * (1 + Math.ceil((Math.ceil((width - x) / dx) * bits) / 8));
  }
  return sum;
}

/**
 * Bytes that Ravia's decoder needs beside the finished pixels (image_png.rs and image_jpeg.rs): the compressed data and
 * the unpacked rows of a PNG, and 5 bytes for every stored sample of a JPEG, whose planes end at whole blocks.
 */
export function decodingBytes(bytes, { width, height, jpeg }) {
  if (!jpeg) {
    let packed = 0;
    for (let at = 8; at + 12 <= bytes.length;) {
      const length = bytes.readUInt32BE(at);
      if (bytes.toString('latin1', at + 4, at + 8) === 'IDAT') packed += length;
      at += 12 + length;
    }
    return packed + rowBytes(bytes, width, height) + 1;
  }
  const at = frame(bytes);
  const [h, v] = [bytes[at + 11] >> 4, bytes[at + 11] & 15];
  return 5 * 64 * Math.ceil(width / (8 * h)) * Math.ceil(height / (8 * v)) * (h * v + bytes[at + 9] - 1);
}

/** The media type of an image that Ravia reads, or null. */
export function mimeType(bytes) {
  if (isKtx2(bytes)) return 'image/ktx2';
  return isPng(bytes) ? 'image/png' : isJpeg(bytes) ? 'image/jpeg' : null;
}

/** Another image format by name, for the message. */
function foreign(bytes) {
  const text = (from, to) => bytes.toString('latin1', from, to);
  if (text(0, 4) === 'RIFF' && text(8, 12) === 'WEBP') return 'a WebP image';
  if (text(0, 4) === 'DDS ') return 'a DDS image';
  return text(4, 12) === 'ftypavif' ? 'an AVIF image' : 'no image that this tool knows';
}

/** Bits per channel that each colour type of a PNG allows. */
const DEPTHS = { 0: [1, 2, 4, 8, 16], 2: [8, 16], 3: [1, 2, 4, 8], 4: [8, 16], 6: [8, 16] };

/** Checks the first chunk of a PNG as the decoder does (image_png.rs), with its checksum. */
function validHeader(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes.subarray(12, 29)) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit++) crc = (crc >>> 1) ^ (crc & 1 ? 0xedb88320 : 0);
  }
  const [depth, colour, compression, filter, interlace] = bytes.subarray(24, 29);
  return (crc ^ 0xffffffff) >>> 0 === bytes.readUInt32BE(29) && Boolean(DEPTHS[colour]?.includes(depth)) && !compression && !filter && interlace < 2;
}

/** Refuses an image that stays as it is and that Ravia's reader would refuse on every device (validate.rs). */
export function checkImage(bytes, declared, name) {
  const mime = mimeType(bytes);
  if (!mime) throw new ModelError(`${name} is ${foreign(bytes)}; Ravia reads PNG, JPEG and KTX2`);
  if (declared !== undefined && declared !== mime) throw new ModelError(`${name} says that it is ${declared}, but it is ${mime}`);
  if (mime === 'image/ktx2') return;
  const size = imageSize(bytes);
  const damaged = new ModelError(`${name} is damaged: its header is not valid`);
  if (!size || !size.width || !size.height || (!size.jpeg && !validHeader(bytes))) throw damaged;
  if (!size.jpeg) return;
  const at = frame(bytes);
  const parts = Array.from({ length: bytes[at + 9] }, (_, i) => bytes.subarray(at + 10 + i * 3, at + 13 + i * 3)); // number, sampling, table
  if (new Set(parts.map(([id]) => id)).size !== parts.length || parts.some(([, , table]) => table > 3)) throw damaged;
  // Only the first of three components may have twice the resolution of the others.
  const sampled = parts.every(([, sampling], i) => (parts.length === 3 && i === 0 ? [0x11, 0x12, 0x21, 0x22] : [0x11]).includes(sampling));
  if (![0xc0, 0xc1, 0xc2].includes(bytes[at + 1]) || bytes[at + 4] !== 8 || ![1, 3].includes(parts.length) || !sampled) throw new ModelError(`${name} is a kind of JPEG that Ravia does not read; save it as an ordinary JPEG or PNG`);
}
