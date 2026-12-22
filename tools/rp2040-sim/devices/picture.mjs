// What a simulated display shows, as a PNG file (spi-parts.mjs: --spi 0=pcd8544@17,20,21=screen.png), to look at or to
// compare: 8 bits each of red, green and blue, no filter (PNG, W3C Recommendation, 2nd edition, 10 November 2003,
// sections 5 and 11).

import { writeFileSync } from 'node:fs';
import { deflateSync } from 'node:zlib';

const CRCS = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) {
    c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  }

  return c >>> 0;
});

function chunk(type, data) {
  const bytes = Buffer.concat([Buffer.from(type, 'latin1'), data]);
  let crc = 0xffffffff;
  for (const byte of bytes) {
    crc = CRCS[(crc ^ byte) & 0xff] ^ (crc >>> 8);
  }

  const length = Buffer.alloc(4);
  length.writeUInt32BE(data.length);
  const check = Buffer.alloc(4);
  check.writeUInt32BE((crc ^ 0xffffffff) >>> 0);
  return Buffer.concat([length, bytes, check]);
}

// Writes a picture of width by height pixels, each as pixel(x, y) gives it, 0xRRGGBB, zoom pixels a side in the file.
export function writePng(path, width, height, pixel, zoom = 1) {
  const rows = [];
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + 3 * width * zoom);
    for (let x = 0; x < width; x++) {
      const color = pixel(x, y);
      for (let i = 0; i < zoom; i++) {
        row.writeUIntBE(color, 1 + 3 * (x * zoom + i), 3);
      }
    }

    for (let i = 0; i < zoom; i++) {
      rows.push(row);
    }
  }

  const header = Buffer.alloc(13);
  header.writeUInt32BE(width * zoom, 0);
  header.writeUInt32BE(height * zoom, 4);
  header.set([8, 2, 0, 0, 0], 8);
  writeFileSync(path, Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', header),
    chunk('IDAT', deflateSync(Buffer.concat(rows))), chunk('IEND', Buffer.alloc(0))]));
}
