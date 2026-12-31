// EXP-C: what the proofs of the chosen-documents files share (inv3/export.mjs, exf1.mjs): POST <base>/<list>/export { ids, format }, and
// what its PDF and its sheet say. Reads the PDF with pdftotext (poppler-utils).
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { eq, ok, sleep } from './lib.mjs';
import { compact, pdfForm, pdfText } from './ex1.mjs';
import { zipParts } from './ziplib.mjs';

/** `base`: the module's address. `t`: the run's tag, the last word of the names it made. `reader`: whose token asks when none is given. */
export function exportReader(base, t, reader) {
  const out = mkdtempSync(join(tmpdir(), 'kproof-exp-'));
  const ask = async (list, ids, format, token = reader) => {
    const send = () => fetch(`${API_URL}${base}/${list}/export`, {
      method: 'POST', headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' }, body: JSON.stringify({ ids, format }),
    });
    let res = await send();
    if (res.status === 429) { // the exports are limited per minute, and other runners export too
      await sleep(61_000);
      res = await send();
    }
    return { status: res.status, headers: res.headers, body: Buffer.from(await res.arrayBuffer()) };
  };
  const refused = async (what, status, code, ...args) => {
    const r = await ask(...args);
    eq(r.status, status, what);
    if (code) eq(JSON.parse(r.body.toString('utf8')).title, code, `${what}: the code`);
  };
  /** The pages of a PDF, as compact words. */
  const pages = async (list, ids, token = reader) => {
    const r = await ask(list, ids, 'pdf', token);
    eq(r.status, 200, 'pdf');
    eq(r.headers.get('content-type'), 'application/pdf', 'content type');
    const file = join(out, `${Math.random().toString(36).slice(2)}.pdf`);
    writeFileSync(file, r.body);
    // A time stays apart from its date: «31/12/2026 00:19» without its space has a «600» that no price wrote.
    return pdfText(file).replace(/(\d{4})\s+(\d{2}:\d{2})/g, '$1|$2').split('\f').slice(0, -1).map(compact);
  };
  // A name with this run's tag is looked for by its words: pdftotext reads two near cells as one line, and mixes them.
  const has = (page, ...texts) => texts.forEach((text) => {
    const parts = text.endsWith(` ${t}`) ? [text.slice(0, -t.length - 1).replace(/^KPROOF-/, ''), t] : [text]; // the hyphen moves too
    ok(parts.every((part) => page.includes(compact(pdfForm(part)))), `«${text}» is not on the page`);
  });
  const hasNot = (page, ...words) => words.forEach((w) => ok(!page.includes(compact(pdfForm(w))), `«${w}» is on the page`));
  const count = (page, word) => page.split(compact(pdfForm(word))).length - 1;
  /** The cells of the sheet, row by row. */
  const sheet = async (list, ids, token = reader) => {
    const r = await ask(list, ids, 'xlsx', token);
    eq(r.status, 200, 'xlsx');
    const xml = zipParts(r.body).get('xl/worksheets/sheet1.xml') ?? [...zipParts(r.body)].find(([n]) => /^xl\/worksheets\/[^/]+\.xml$/.test(n))[1];
    return [...xml.toString('utf8').matchAll(/<(?:x:)?row\b[^>]*>(.*?)<\/(?:x:)?row>/gs)]
      .map(([, row]) => [...row.matchAll(/<(?:x:)?c\b[^>]*?(?:\/>|>(.*?)<\/(?:x:)?c>)/gs)].map(([, c]) => (c ?? '').replace(/<[^>]+>/g, '').replace(/[\u200e\u200f\u202a-\u202e\u2066-\u2069]/g, '')));
  };
  const rowOf = (rows, number) => rows.find((r) => r.includes(number)) ?? ok(false, `no row of ${number}`);
  return { ask, refused, pages, has, hasNot, count, sheet, rowOf };
}
