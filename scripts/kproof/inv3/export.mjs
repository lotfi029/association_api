// EXP-C: the documents chosen in a list, in one file: POST /api/inventory/{documents,purchase-orders,lendings}/export { ids, format }.
//   node scripts/kproof/inv3/run.mjs export      (reads the files with pdftotext: poppler-utils)
import { execFileSync } from 'node:child_process';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { API_URL } from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, freshNationalId, ok, sleep, suite, today, userToken } from '../proofs/lib.mjs';
import { compact, pdfForm, pdfText } from '../proofs/ex1.mjs';
import { zipParts } from '../proofs/ziplib.mjs';
import { conversion, families, group, plainItem, roleOnlyUser, tag, unit } from './inv3lib.mjs';

const R = { pr: 'purchase-receipts', si: 'stock-issues', st: 'stock-transfers', sa: 'stock-adjustments' };
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF EXP', ...h,
});
const NOWHERE = '0193a000-0000-7000-8000-0000000fffff';

export default async function exported(admin) {
  const s = suite('inv3-export');
  const t = tag();
  const out = mkdtempSync(join(tmpdir(), 'kproof-exp-'));
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const carton = await unit(admin, 'كرتونة', 'ctn', false);
  await conversion(admin, carton, piece, 12);
  const food = await group(admin, 'مواد غذائية');
  const rice = await plainItem(admin, `KPROOF أرز تصدير ${t}`, food, piece);
  const chair = await plainItem(admin, `KPROOF كرسي تصدير ${t}`, await group(admin, 'أجهزة تعويضية'), piece);
  const warehouse = async (name) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: null, nameAr: `${name} ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF EXP',
  })).id;
  const main = await warehouse('KPROOF مخزن تصدير');
  const other = await warehouse('KPROOF مخزن ثان');
  const vendor = (await api('POST', '/api/suppliers', admin, {
    nameAr: `KPROOF مورد تصدير ${t}`, supplierType: 'Vendor', phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF EXP',
  })).id;
  const [family] = await families(admin, 1);
  const manager = await userToken(admin, await roleOnlyUser(admin, 'InventoryManager', 'im-po'));
  const keeper = await userToken(admin, await roleOnlyUser(admin, 'Storekeeper', 'storekeeper'));

  const draft = async (k, h, lines) => {
    const { id } = await api('POST', `/api/inventory/${R[k]}`, admin, { header: header(h), lines });
    return { id, number: (await api('GET', `/api/inventory/documents/${id}`, admin)).header.number, url: `/api/inventory/${R[k]}/${id}` };
  };
  const finished = async (...args) => {
    const d = await draft(...args);
    await api('POST', `${d.url}/submit`, admin, {});
    return d;
  };

  const ask = async (list, ids, format, token = manager) => {
    const send = () => fetch(`${API_URL}/api/inventory/${list}/export`, {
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
  const pages = async (list, ids, token = manager) => {
    const r = await ask(list, ids, 'pdf', token);
    eq(r.status, 200, 'pdf');
    eq(r.headers.get('content-type'), 'application/pdf', 'content type');
    const file = join(out, `${Math.random().toString(36).slice(2)}.pdf`);
    writeFileSync(file, r.body);
    return pdfText(file).split('\f').slice(0, -1).map(compact);
  };
  // A name with this run's tag is looked for by its words: pdftotext reads two near cells as one line, and mixes them.
  const has = (page, ...texts) => texts.forEach((text) => {
    const parts = text.endsWith(` ${t}`) ? [text.slice(0, -t.length - 1), t] : [text];
    ok(parts.every((part) => page.includes(compact(pdfForm(part)))), `«${text}» is not on the page`);
  });
  const hasNot = (page, ...words) => words.forEach((w) => ok(!page.includes(compact(pdfForm(w))), `«${w}» is on the page`));
  /** The cells of the sheet, row by row. */
  const sheet = async (list, ids) => {
    const r = await ask(list, ids, 'xlsx');
    eq(r.status, 200, 'xlsx');
    const xml = zipParts(r.body).get('xl/worksheets/sheet1.xml') ?? [...zipParts(r.body)].find(([n]) => /^xl\/worksheets\/[^/]+\.xml$/.test(n))[1];
    return [...xml.toString('utf8').matchAll(/<(?:x:)?row\b[^>]*>(.*?)<\/(?:x:)?row>/gs)]
      .map(([, row]) => [...row.matchAll(/<(?:x:)?c\b[^>]*?(?:\/>|>(.*?)<\/(?:x:)?c>)/gs)].map(([, c]) => (c ?? '').replace(/<[^>]+>/g, '').replace(/[\u200e\u200f\u202a-\u202e\u2066-\u2069]/g, '')));
  };
  const rowOf = (rows, number) => rows.find((r) => r.includes(number)) ?? ok(false, `no row of ${number}`);

  const receipt = await finished('pr', { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor, referenceNumber: `REF${t}` }, [line(rice, 5, { uomId: carton, rate: 120 })]);
  const open = await draft('si', { sourceWarehouseId: main, issueTo: 'Family', familyId: family }, [line(rice, 7)]);
  const cancelled = await finished('si', { sourceWarehouseId: main, issueTo: 'Internal', reason: 'KPROOF للمكتب' }, [line(rice, 3)]);
  await api('POST', `${cancelled.url}/cancel`, admin, { reason: `KPROOF إلغاء ${t}` });

  await s.proof('EXP.1', 'three documents in one PDF: each from a new page, in the order asked, counted by itself, on the letterhead', async () => {
    const p = await pages('documents', [cancelled.id, receipt.id, open.id]);
    eq(p.length, 3, 'pages');
    [cancelled, receipt, open].forEach((d, i) => has(p[i], d.number, 'رواد للأعمال الخيرية', 'صفحة 1 من 1'));
    has(p[1], 'استلام مشتريات', `KPROOF مورد تصدير ${t}`, `KPROOF مخزن تصدير ${t}`, `KPROOF أرز تصدير ${t}`, `REF${t}`, '5 كرتونة', '60 قطعة');
    eq((await pages('documents', [receipt.id, receipt.id])).length, 1, 'one document asked for twice');
  });

  await s.proof('EXP.2', 'a draft says «مسودة» and a cancelled one «ملغى» across the page, a finished one neither', async () => {
    const [d, c, f] = await pages('documents', [open.id, cancelled.id, receipt.id]);
    const count = (page, word) => page.split(compact(pdfForm(word))).length - 1;
    eq(count(d, 'مسودة'), 2, 'the draft: its status and the stamp');
    eq(count(c, 'ملغى'), 2, 'the cancelled one: its status and the stamp');
    has(c, `KPROOF إلغاء ${t}`);
    hasNot(f, 'مسودة', 'ملغى');
  });

  await s.proof('EXP.3', 'prices are on a receipt for who may see them, never on what is handed over', async () => {
    const [mine, issue] = await pages('documents', [receipt.id, open.id]);
    has(mine, 'سعر الوحدة', '600');
    hasNot(issue, 'سعر الوحدة', 'القيمة');
    const [theirs] = await pages('documents', [receipt.id], keeper);
    has(theirs, receipt.number, `KPROOF أرز تصدير ${t}`);
    hasNot(theirs, 'سعر الوحدة', '600');
  });

  await s.proof('EXP.4', 'the sheet has a row for each document, in the order asked, with a value for the receipt', async () => {
    const rows = await sheet('documents', [open.id, receipt.id]);
    const at = (d) => rows.indexOf(rowOf(rows, d.number));
    ok(at(open) < at(receipt), 'the order');
    ok(['استلام مشتريات', 'منفَّذ', `KPROOF مورد تصدير ${t}`, `KPROOF مخزن تصدير ${t}`, '600'].every((w) => rowOf(rows, receipt.number).includes(w)), `the receipt: ${rowOf(rows, receipt.number)}`);
    ok(rowOf(rows, open.number).includes('مسودة'), 'the draft says so');
  });

  await s.proof('EXP.5', 'who may not: 403 for a sheet without Reports.Export, 404 for a document that is not theirs, 400 for a bad request', async () => {
    await refused('a storekeeper asks for the sheet', 403, 'Report.ExportNotPermitted', 'documents', [receipt.id], 'xlsx', keeper);
    await refused('no such document beside a real one', 404, 'Doc.NotFound', 'documents', [receipt.id, NOWHERE], 'pdf');
    for (const [what, ids, format] of [['no ids', [], 'pdf'], ['null', null, 'pdf'], ['a CSV', [receipt.id], 'csv'], ['101 documents', Array.from({ length: 101 }, (_, i) => NOWHERE.slice(0, -3) + String(i).padStart(3, '0')), 'pdf']]) {
      await refused(what, 400, null, 'documents', ids, format);
    }
    await refused('no such order', 404, null, 'purchase-orders', [NOWHERE], 'pdf');
    await refused('no such loan', 404, null, 'lendings', [NOWHERE], 'pdf');
    eq((await fetch(`${API_URL}/api/inventory/documents/export`, { method: 'POST' })).status, 401, 'no token');
  });

  await s.proof('EXP.6', 'a count shows the balance, what was counted and the difference; a transfer its two warehouses', async () => {
    const count = await draft('sa', { targetWarehouseId: main, reason: 'KPROOF جرد' }, [line(rice, 0, { countedQty: 58 })]);
    const move = await draft('st', { sourceWarehouseId: main, targetWarehouseId: other }, [line(rice, 4)]);
    const [c, m] = await pages('documents', [count.id, move.id]);
    has(c, 'تسوية مخزون', 'المعدود', 'الفرق', '58 قطعة', 'KPROOF جرد');
    has(m, 'تحويل بين المخازن', `KPROOF مخزن تصدير ${t}`, `KPROOF مخزن ثان ${t}`, '4 قطعة');
  });

  await s.proof('EXP.7', 'purchase orders: the supplier, the items, the date needed; a row each in the sheet', async () => {
    const order = async (qty) => {
      const { id } = await api('POST', '/api/inventory/purchase-orders', manager, { warehouseId: main, supplierId: vendor, notes: 'KPROOF EXP', requestedDeliveryDate: dayOffset(9) });
      await api('POST', `/api/inventory/purchase-orders/${id}/lines`, manager, { productId: rice, quantity: qty, notes: null });
      return { id, number: (await api('GET', `/api/inventory/purchase-orders/${id}`, manager)).number };
    };
    const a = await order(11);
    const b = await order(13);
    await api('PUT', `/api/inventory/purchase-orders/${b.id}/send`, manager, {}, [204]);
    const [first, second] = await pages('purchase-orders', [a.id, b.id]);
    const [y, m, d] = dayOffset(9).split('-');
    has(first, 'أمر شراء', a.number, 'مسودة', `KPROOF مورد تصدير ${t}`, `KPROOF أرز تصدير ${t}`, '11 قطعة', `${d}/${m}/${y}`);
    has(second, b.number, 'قيد التنفيذ', '13 قطعة');
    hasNot(second, 'مسودة');
    const rows = await sheet('purchase-orders', [a.id, b.id]);
    ok(rowOf(rows, a.number).includes('مسودة') && rowOf(rows, b.number).includes('قيد التنفيذ'), 'the rows');
  });

  await s.proof('EXP.8', 'a loan of devices: who, what and when; the receiver’s national number is not on it', async () => {
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 });
    await finished('pr', { targetWarehouseId: main, receiptKind: 'Purchase', supplierId: vendor }, [line(chair, 1, { rate: 900, serialNumbers: [`WC-${t}-1`] })]);
    const [device] = await api('GET', `/api/inventory/lendable-units?itemId=${chair}`, admin);
    const nationalId = freshNationalId('Male');
    const loan = await api('POST', '/api/inventory/lendings', admin, {
      familyId: family, beneficiaryId: null, warehouseId: main, purpose: 'KPROOF', periodType: 'Fixed', lentOn: null, expectedReturnDate: dayOffset(30),
      receiverName: `KPROOF مستلم ${t}`, receiverNationalId: nationalId, receiverPhone: null, isHistorical: false, notes: null, unitIds: [device.id],
    });
    const [p] = await pages('lendings', [loan.id]);
    has(p, 'إعارة أجهزة', loan.number, 'مسودة', `KPROOF مستلم ${t}`, `KPROOF كرسي تصدير ${t}`, `WC-${t}-1`);
    hasNot(p, nationalId);
    ok(rowOf(await sheet('lendings', [loan.id]), loan.number).includes(`KPROOF مستلم ${t}`), 'the row');
  });

  return s.results;
}
