// OP-122: reads the parts of a .docx / .xlsx (a zip) in Node alone, through the central directory - no python, no file on disk,
// and a stored picture's bytes can't be mistaken for a header, as they can when the file is scanned from its start.
import { createHash } from 'node:crypto';
import { inflateRawSync } from 'node:zlib';

/** Every part of the zip: name → bytes. */
export function zipParts(buf) {
  let end = buf.length - 22;
  while (end >= 0 && buf.readUInt32LE(end) !== 0x06054b50) end--;
  if (end < 0) throw new Error(`not a zip file (${buf.length} bytes)`);
  const parts = new Map();
  let at = buf.readUInt32LE(end + 16);
  for (let left = buf.readUInt16LE(end + 10); left > 0; left--) {
    const method = buf.readUInt16LE(at + 10);
    const size = buf.readUInt32LE(at + 20);
    const nameLength = buf.readUInt16LE(at + 28);
    const local = buf.readUInt32LE(at + 42);
    const start = local + 30 + buf.readUInt16LE(local + 26) + buf.readUInt16LE(local + 28);
    const data = buf.subarray(start, start + size);
    parts.set(buf.subarray(at + 46, at + 46 + nameLength).toString('utf8'), method === 8 ? inflateRawSync(data) : data);
    at += 46 + nameLength + buf.readUInt16LE(at + 30) + buf.readUInt16LE(at + 32);
  }
  return parts;
}

export const sha256 = (bytes) => createHash('sha256').update(bytes).digest('hex');

/** The pictures each matching part points at, by its `.rels`: [[the .rels name, [SHA-256 …]] …]. */
export function pictures(parts, relsPattern) {
  return [...parts.keys()].filter((name) => relsPattern.test(name)).sort().map((name) => {
    const owner = new URL(name.replace(/_rels\/[^/]*$/, ''), 'http://zip/');
    const hashes = [...parts.get(name).toString('utf8').matchAll(/<Relationship\b[^>]*>/g)]
      .filter(([tag]) => /Type="[^"]*\/image"/.test(tag))
      .map(([tag]) => {
        const target = new URL(/Target="([^"]+)"/.exec(tag)[1], owner).pathname.slice(1);
        if (!parts.has(target)) throw new Error(`${name} points at ${target}, which is not in the file`);
        return sha256(parts.get(target));
      });
    return [name, hashes];
  });
}
