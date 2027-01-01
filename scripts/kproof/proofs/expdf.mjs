// association_docs#260: the report on screen as a PDF, for a phone whose browser cannot print: POST /api/exports/pdf. Needs pdftotext
// (poppler-utils). The data is only what the proof sends; no database row is read or made.
//
//   1  the title, who and when, the Arabic file name, and every row of a table of several pages, its header on each page
//   2  the filters, the metrics with their detail, a title, a footer and an empty table's own text, a section with its table, a note, in the page's order
//   3  nothing to print: 400 with an Arabic detail
//   4  malformed shapes: what can be drawn is drawn, the rest is 400, never a 5xx
//   5  a cell of 4000 characters is drawn whole, and no other long text breaks the page; a row that fits a page is never divided
//   6  twelve columns, with a code under a name: every heading and every cell is there; fifteen: no number, date or time is broken
//   7  any signed-in role may ask; no token is 401; more than 5 MB is 413
import { mkdtempSync, writeFileSync } from 'node:fs';
import { request as httpRequest } from 'node:http';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { eq, ok, sleep, suite } from './lib.mjs';
import { compact, pdfForm, pdfText } from './ex1.mjs';

const PDF = '/api/exports/pdf';
const meta = (key, value) => ({ key, value });

export default async function expdf(f) {
  const s = suite('expdf');
  const { admin } = f.tokens;
  const { tag } = f;
  const out = mkdtempSync(join(tmpdir(), 'kproof-expdf-'));

  /** `text`: a body sent as it is, for what JSON.stringify would not write. */
  const ask = async (body, { token = admin, text = JSON.stringify(body) } = {}) => {
    const send = () => fetch(API_URL + PDF, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
      body: text,
    });
    let res = await send();
    if (res.status === 429) { // the exports are limited per minute, and other runners export too
      await sleep(61_000);
      res = await send();
    }
    return { status: res.status, headers: res.headers, body: Buffer.from(await res.arrayBuffer()) };
  };
  /** What a body said to have `bytes` bytes is answered. Only its first is sent: the API refuses at once and closes, and a door before it
   * that is still writing the rest says 502 in its place. */
  const statusOfSize = (bytes) => new Promise((done, failed) => {
    const headers = { 'Content-Type': 'application/json', 'Content-Length': bytes, Authorization: `Bearer ${admin}` };
    const call = httpRequest(API_URL + PDF, { method: 'POST', headers, agent: false, timeout: 20_000 }, (res) => {
      done(res.statusCode);
      call.destroy();
    });
    call.on('timeout', () => call.destroy(new Error('no answer'))).on('error', failed);
    call.write('{');
  });
  /** The pages of the PDF of `body`; `pages`: as compact words. */
  const rawPages = async (body) => {
    const r = await ask(body);
    eq(r.status, 200, `the PDF (${r.status === 200 ? '' : r.body.toString('utf8').slice(0, 200)})`);
    eq(r.headers.get('content-type'), 'application/pdf', 'content type');
    const file = join(out, `${Math.random().toString(36).slice(2)}.pdf`);
    writeFileSync(file, r.body);
    return pdfText(file).split('\f').slice(0, -1);
  };
  const pages = async (body) => (await rawPages(body)).map(compact);
  const has = (page, ...texts) => texts.forEach((t) => ok(page.includes(compact(pdfForm(t))), `«${t}» is not on the page`));

  await s.proof(1, 'The title, who and when, the file name, and every row of a long table with its header on each page', async () => {
    const body = {
      title: 'KPROOF كشف الحركة', fileName: `KPROOF-كشف-الحركة-${tag}`,
      tables: [{ columns: ['الكود', 'البيان', 'القيمة'], rows: Array.from({ length: 120 }, (_, i) => [`R${1001 + i}X`, 'صنف', `${5001 + i}`]) }],
    };
    const r = await ask(body);
    eq(r.status, 200, 'status');
    const name = decodeURIComponent((r.headers.get('content-disposition') ?? '').split("filename*=UTF-8''")[1] ?? '');
    eq(name, `KPROOF-كشف-الحركة-${tag}.pdf`, 'the file name');
    ok((r.headers.get('content-disposition') ?? '').startsWith('attachment'), 'an attachment');
    const p = await pages(body);
    ok(p.length >= 3, `several pages: ${p.length}`);
    has(p[0], 'كشف الحركة', 'تاريخ التصدير', 'صدّره', 'رواد');
    p.forEach((page) => has(page, 'الكود', 'البيان', 'القيمة'));
    const all = p.join('');
    for (let i = 0; i < 120; i++) has(all, `R${1001 + i}X`, `${5001 + i}`);
  });

  await s.proof(2, 'The filters, the metrics with their detail, the footer, a section with its own table, and a note, in order', async () => {
    const metrics = ['الوارد', 'المنصرف', 'الرصيد', 'العهدة', 'التالف'].map((label, i) => ({ label, value: `${i + 1}00.25`, detail: i === 1 ? null : `تفصيل ${label}` }));
    const all = (await pages({
      title: 'KPROOF تقرير', fileName: 'KPROOF', meta: [meta('الفترة', 'نوفمبر'), meta('المخزن', 'KPROOF-مخزن')], metrics,
      tables: [
        { title: 'جدول رئيسي', columns: ['الاسم', 'القيمة'], rows: [['بند أول', '10'], ['بند ثان', '20']], footer: ['المجموع', '3077'], empty: null },
        { title: null, columns: ['الاسم'], rows: [], footer: null, empty: 'لم يسجل شيء' },
      ],
      sections: [{ title: 'قسم فرعي', metrics: [{ label: 'مؤشر القسم', value: '77', detail: 'شرح القسم' }], notes: ['تنبيه القسم'],
        tables: [{ title: 'جدول القسم', columns: ['الصنف'], rows: [['زيت طعام']], footer: null, empty: null }] }],
      notes: ['ختام التقرير'],
    })).join('');
    has(all, 'الفترة', 'نوفمبر', 'المخزن', 'القيمة', 'بند أول', 'بند ثان', '3077', '77', 'تنبيه القسم', ...metrics.flatMap((m) => [m.label, m.value, ...(m.detail ? [m.detail] : [])]));
    const order = ['الفترة', 'الوارد', 'جدول رئيسي', 'المجموع', 'لم يسجل شيء', 'قسم فرعي', 'مؤشر القسم', 'شرح القسم', 'تنبيه القسم', 'جدول القسم', 'زيت طعام', 'ختام التقرير'];
    has(all, ...order);
    let at = 0;
    for (const word of order) {
      at = all.indexOf(compact(pdfForm(word)), at);
      ok(at >= 0, `«${word}» is not after what the page shows before it`);
    }
  });

  await s.proof(3, 'Nothing to print is 400 with an Arabic detail', async () => {
    const bodies = [
      '{}', 'null', '', JSON.stringify({ title: 'KPROOF', fileName: 'KPROOF', meta: [meta('الفترة', 'نوفمبر')], metrics: [], notes: null, tables: [], sections: null }),
    ];
    for (const text of bodies) {
      const r = await ask(null, { text });
      const said = r.body.toString('utf8');
      eq(r.status, 400, `«${text}»`);
      const problem = JSON.parse(said);
      eq(problem.title, 'Export.NothingToPrint', `the code of «${text}»`);
      ok(/[\u0600-\u06FF]/.test(problem.detail), `an Arabic detail: ${problem.detail}`);
    }
  });

  await s.proof(4, 'Malformed shapes: what can be drawn is drawn, the rest is 400, never a 5xx', async () => {
    const all = (await pages({
      title: null, fileName: null, meta: [null, {}, meta('المخزن', null)], metrics: [null, {}, { label: 'مؤشر بلا قيمة' }], notes: [null, '', 'ملاحظة باقية'],
      tables: [
        null, {}, { columns: [], rows: [] }, { columns: null, rows: [['خلية بلا عمود']] },
        { columns: ['الاسم', null], rows: [null, [], [null, null], ['صف قصير'], ['صف طويل', '7', 'خلية زائدة']], footer: ['مجموع قصير'] },
      ],
      sections: [null, {}, { title: null, tables: [{ columns: ['الصنف'], rows: [['صنف بلا قسم']] }] }],
    })).join('');
    has(all, 'المخزن', 'مؤشر بلا قيمة', 'خلية بلا عمود', 'صف قصير', 'صف طويل', 'خلية زائدة', 'مجموع قصير', 'صنف بلا قسم', 'ملاحظة باقية');
    const wide = { title: 'KPROOF', tables: [{ columns: Array.from({ length: 200 }, (_, i) => `${i}`), rows: [] }] };
    for (const text of ['{', '[]', '{"tables":{}}', '{"tables":[{"columns":["KPROOF"],"rows":"KPROOF"}]}', '{"tables":[{"columns":["KPROOF"],"rows":[[1]]}]}',
      '{"tables":[{"columns":[],"rows":[]}],"sections":[null],"metrics":[null],"notes":[null]}', JSON.stringify(wide)]) {
      eq((await ask(null, { text })).status, 400, text.slice(0, 90));
    }
  });

  await s.proof(5, 'A cell of 4000 characters is drawn whole, between the rows around it; no other long text breaks the page', async () => {
    const words = (mark, n) => Array.from({ length: n }, (_, i) => `${mark}${1001 + i}`);
    const cell = words('W', 666);
    ok(cell.join(' ').length >= 3995, 'the length');
    const p = await pages({ title: 'KPROOF', fileName: 'KPROOF',
      tables: [{ columns: ['الكود', 'البيان', 'القيمة'], rows: [['FIRST', 'صنف', '1'], ['LONG', cell.join(' '), '2'], ['LAST', 'صنف', '3']] }] });
    has(p.join(''), 'FIRST', 'LONG', 'LAST', ...cell);
    // A row that fits a page is never divided: its code, and the first and the last word of its three lines, are on one page.
    const rows = Array.from({ length: 60 }, (_, i) => [`Q${1001 + i}X`, `A${1001 + i}X\nB\nZ${1001 + i}X`]);
    const whole = await pages({ title: 'KPROOF', tables: [{ columns: ['الكود', 'البيان'], rows }] });
    ok(whole.length >= 3, `several pages: ${whole.length}`);
    for (const [code] of rows) has(whole.find((page) => page.includes(code)) ?? '', code, code.replace('Q', 'A'), code.replace('Q', 'Z'));
    const long = (mark) => words(mark, 666).join(' ');
    const other = await pages({ title: long('T'), fileName: long('F'), meta: [meta(long('K'), long('V'))], metrics: [{ label: long('L'), value: long('M'), detail: long('D') }],
      tables: [{ title: long('B'), columns: ['الكود', long('H').slice(0, 199)], rows: [['ROW', '1']], footer: [long('G'), '2'] }], sections: [{ title: long('S'), notes: [long('N')] }] });
    has(other.join(''), ...['L', 'M', 'D', 'B', 'G', 'S', 'N'].flatMap((mark) => [`${mark}1001`, `${mark}1666`]), 'H1001', 'ROW');
  });

  await s.proof(6, 'Twelve columns: every heading and every cell is there, and a code stands on its own line under its name', async () => {
    const headings = ['الكود', 'الاسم', 'المخزن', 'الوحدة', 'الوارد', 'المنصرف', 'المرتجع', 'التالف', 'الرصيد', 'السعر', 'القيمة', 'الحالة'];
    const rows = Array.from({ length: 40 }, (_, r) => headings.map((_, c) => (c === 1 ? `صنف\nN${1001 + r}` : `${100 + c}${10 + r}`)));
    const p = await pages({ title: 'KPROOF', fileName: 'KPROOF', tables: [{ columns: headings, rows }] });
    p.forEach((page) => has(page, ...headings));
    has(p.join(''), 'صنف', ...rows.flat().map((cell) => cell.split('\n').at(-1)));
    // The register of the finance's documents, the widest report: no number, date or time is broken into two lines.
    const who = 'KPROOF محاسب · 14/03/2026 01:18';
    const register = ['المستند', 'الحالة', 'التاريخ', 'المبلغ', 'الصندوق', 'الحساب', 'البند', 'آلي', 'يحتاج مراجعة', 'المصدر', 'أنشأه', 'أرسله', 'رحّله', 'رفضه', 'ألغاه'];
    const words = (await rawPages({ title: 'KPROOF', tables: [{ columns: register,
      rows: [['صرف\nINC_000008', 'مسودة', '14/03/2026', '12,345.50 ج.م.', 'صندوق القرض الحسن MYDN58FA', 'خزينة كفالات MYDN58FA', 'مشتريات المخزن', 'نعم', '—', 'المخزن', who, who, who, '—', '—']] }] })).join(' ').split(/\s+/);
    eq(words.filter((w) => w.includes('INC_000008')).length, 1, 'the number on one line');
    eq(words.filter((w) => w.includes('14/03/2026')).length, 4, 'every date on one line');
    eq(words.filter((w) => w.includes('12,345.50')).length, 1, 'the amount on one line');
  });

  await s.proof(7, 'Any signed-in role may ask; no token is 401; more than 5 MB is 413', async () => {
    const body = { title: 'KPROOF', fileName: 'KPROOF', tables: [{ columns: ['الكود'], rows: [['KPROOF']] }] };
    for (const [role, token] of Object.entries(f.tokens)) eq((await ask(body, { token })).status, 200, role);
    eq((await ask(body, { token: null })).status, 401, 'no token');
    eq(await statusOfSize(5 * 1024 * 1024 + 1), 413, 'more than 5 MB');
  });

  return s.results;
}
