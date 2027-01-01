// Dev-only F2d inputs. No downloaded image data. RGBE, top-down rows, planar Radiance RLE.
// Use integer coordinates throughout so the encoded fixtures do not depend on libm rounding.
import { writeFileSync } from 'node:fs';

const axes = ['px', 'nx', 'py', 'ny', 'pz', 'nz'];
const tints = [[190, 43, 26], [23, 137, 163], [63, 180, 51], [133, 34, 139], [44, 58, 187], [211, 157, 41]];

function pixel(x, y, i) {
  // 128² local coordinates. Each face has a different ceiling light, vertical gradient,
  // and a one-to-six bar label read left to right with the origin in the upper left.
  const [r, g, b] = tints[i];
  const dx = x - (25 + i * 13);
  const dy = y - (26 + i % 3 * 11);
  if (dx * dx + dy * dy < 100) return [224, 212, 169, 132];
  if (x >= 8 && x < 8 + (i + 1) * 7 && (x - 8) % 7 < 4 && y >= 7 && y < 20) return [222, 243, 244, 129];
  if (x > 97 && x < 104 && y > 45 && y < 103) return [90, 165, 212, 131];
  const shade = 224 - y + (x >> 2);
  return [r * shade >> 8, g * shade >> 8, b * shade >> 8, y < 82 ? 128 : 127];
}

function encode(name, width, height, sample) {
  const bytes = [...Buffer.from('#?RADIANCE\n# Ravia Three ' + name + '\nFORMAT=32-bit_rle_rgbe\n\n-Y ' + height + ' +X ' + width + '\n')];
  for (let y = 0; y < height; y++) {
    bytes.push(2, 2, width >> 8, width & 255);
    const row = Array.from({ length: width }, (_, x) => sample(x, y));
    for (let c = 0; c < 4; c++) {
      const values = row.map(p => p[c]);
      const run = (x) => {
        let n = 1;
        while (n < 127 && x + n < width && values[x + n] === values[x]) n++;
        return n;
      };
      for (let x = 0; x < width;) {
        const n = run(x);
        if (n >= 4) {
          bytes.push(128 + n, values[x]);
          x += n;
        } else {
          const start = x++;
          while (x < width && x - start < 128 && run(x) < 4) x++;
          bytes.push(x - start, ...values.slice(start, x));
        }
      }
    }
  }
  const target = name === 'studio'
    ? new URL('../../assets/fixtures/environments/studio.hdr', import.meta.url)
    : new URL('../../tests/Ravia.Three.Tests/Goldens/three-r186/textures/' + name + '.hdr', import.meta.url);
  writeFileSync(target, Buffer.from(bytes));
}

axes.forEach((name, i) => encode(name, 128, 128, (x, y) => pixel(x, y, i)));
encode('studio', 512, 256, (x, y) => pixel(x % 128, y >> 1, [1, 4, 0, 5][x >> 7]));
