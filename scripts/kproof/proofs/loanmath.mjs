// FINANCE rev. 2 L4: an independent JavaScript mirror of the association's loan sheet (docs/FINANCE-R2-ANALYSIS.md §3.1),
// used as the expected values of the LoanMath proof (fin11 1, 8). It is NOT a port of the C# LoanMath: it follows the
// spreadsheet's formulas directly - EDATE with the month-end clamp, DATEDIF "m", the paid count by amount (I-1), paid in
// full by balance (I-2), the last installment absorbing the rounding (I-3). It is anchored to the spec by
// `checkAgainstTable()`, which must reproduce every cell of the analysis §3.2 table at today = 2026-10-04, g = 5.

const parse = (s) => { const [y, m, d] = s.split('-').map(Number); return { y, m, d }; };
const fmt = (o) => `${o.y}-${String(o.m).padStart(2, '0')}-${String(o.d).padStart(2, '0')}`;
const cmp = (a, b) => (a.y - b.y) || (a.m - b.m) || (a.d - b.d);
const round2 = (x) => Math.round((x + Number.EPSILON) * 100) / 100;

/** EDATE(date, k): k months later, the day clamped to the month's last day (31 Jan → 28/29 Feb). */
export function edate(s, k) {
  const a = parse(s);
  const t = a.y * 12 + (a.m - 1) + k;
  const y = Math.floor(t / 12);
  const m = (t % 12) + 1;
  const last = new Date(Date.UTC(y, m, 0)).getUTCDate();
  return fmt({ y, m, d: Math.min(a.d, last) });
}

export function addDays(s, n) {
  const a = parse(s);
  const x = new Date(Date.UTC(a.y, a.m - 1, a.d + n));
  return fmt({ y: x.getUTCFullYear(), m: x.getUTCMonth() + 1, d: x.getUTCDate() });
}

/** DATEDIF(start, end, "m"). */
export function datedif(s, e) {
  const a = parse(s);
  const b = parse(e);
  let n = (b.y - a.y) * 12 + (b.m - a.m);
  if (b.d < a.d) n -= 1;
  return Math.max(0, n);
}

/** The terms of a funding type: net = ROUND(value × (1 − rate), 2), N = ROUND(net ÷ M, 2), last = net − N × (M − 1). */
export function terms(value, rate, months) {
  const net = round2(value * (1 - rate));
  const n = round2(net / months);
  return { net, n, last: round2(net - n * (months - 1)) };
}

/**
 * The sheet's columns for one loan.
 * loan: { p (execution date), m, value, rate, collected (S), paidThisMonth (Z), status: 'Active'|'Paid'|'WrittenOff'|'Cancelled'|'NotPaidOut', writtenOff }
 */
export function compute(loan, today, grace) {
  const { net, n, last } = terms(loan.value, loan.rate, loan.m);
  const s = loan.collected;
  const t = Math.max(0, round2(net - s - (loan.writtenOff ?? 0)));
  // Q: allocation is oldest first, so the paid installments are the first Q fully covered by S.
  let left = s;
  let q = 0;
  for (let k = 1; k <= loan.m; k += 1) {
    const amount = k === loan.m ? last : n;
    if (left + 1e-9 >= amount) { left = round2(left - amount); q += 1; } else break;
  }
  const g = addDays(today, -grace);
  const v = cmp(parse(g), parse(loan.p)) <= 0 ? 0 : Math.min(loan.m, datedif(loan.p, g));
  const w = Math.max(0, v - q);
  const td = parse(today);
  const pd = parse(loan.p);
  const x = Math.max(0, Math.min(loan.m, (td.y - pd.y) * 12 + td.m - pd.m) - q);
  const y = round2(Math.min(t, x * n));
  const aa = t > 0 ? edate(loan.p, q + 1) : null;
  let status;
  if (loan.status === 'WrittenOff') status = 'WrittenOff';
  else if (loan.status === 'Cancelled') status = 'Cancelled';
  else if (loan.status === 'NotPaidOut') status = 'NotStarted';
  else if (t === 0) status = 'Paid';
  else if (w > 0) status = 'Late';
  else if (cmp(pd, td) > 0) status = 'NotStarted';
  else status = 'Regular';
  return { n, last, net, s, t, q, v, w, x, y, z: loan.paidThisMonth ?? 0, aa, ab: edate(loan.p, loan.m), status };
}

// ---------------- the prototype's 10 loans (finance-v2-prototype.html:802-811) ----------------

export const TYPES = {
  T1: { name: 'مشروع صغير — 12 شهر', value: 12000, rate: 0.10, m: 12 },
  T2: { name: 'ماشية — 20 شهر', value: 20000, rate: 0.05, m: 20 },
  T3: { name: 'بقالة — 12 شهر', value: 10000, rate: 0, m: 12 },
};

const monthly = (start, count, amount) => Array.from({ length: count }, (_, i) => [edate(start, i), amount]);

export const LOANS = [
  { no: 1, c: 'إبشواي', v: 'قصر الباسل', pj: 'بقالة', t: 'T1', reg: '2026-03-15', ov: null, pay: monthly('2026-04-15', 4, 900) },
  { no: 2, c: 'إبشواي', v: 'أبو دنقاش', pj: 'خياطة', t: 'T1', reg: '2026-01-10', ov: null, pay: monthly('2026-02-10', 8, 900) },
  { no: 3, c: 'يوسف الصديق', v: 'النزلة', pj: 'ماشية', t: 'T2', reg: '2025-11-01', ov: null, pay: [...monthly('2025-12-01', 8, 950), ['2026-08-03', 500], ['2026-09-02', 1400]] },
  { no: 4, c: 'طامية', v: 'المظاطلي', pj: 'دواجن', t: 'T3', reg: '2025-09-20', ov: null, pay: [...monthly('2025-10-20', 11, 833.33), ['2026-09-20', 833.37]] },
  { no: 5, c: 'طامية', v: 'قصر رشوان', pj: 'عربة خضار', t: 'T1', reg: '2026-05-05', ov: null, pay: monthly('2026-06-05', 2, 900) },
  { no: 6, c: 'إبشواي', v: 'الشواشنة', pj: 'ماشية', t: 'T2', reg: '2026-09-25', ov: null, pay: [] },
  { no: 7, c: 'يوسف الصديق', v: 'قوته', pj: 'بقالة', t: 'T3', reg: '2026-10-01', ov: '2026-10-15', pay: [] },
  { no: 8, c: 'إبشواي', v: 'قصر الباسل', pj: 'دواجن', t: 'T1', reg: '2025-12-01', ov: null, pay: monthly('2026-01-01', 6, 900) },
  { no: 9, c: 'طامية', v: 'المظاطلي', pj: 'خياطة', t: 'T1', reg: '2026-02-20', ov: null, pay: [...monthly('2026-03-20', 7, 900), ['2026-10-02', 900]] },
  { no: 10, c: 'يوسف الصديق', v: 'النزلة', pj: 'ماشية', t: 'T2', reg: '2026-04-10', ov: null, pay: monthly('2026-05-10', 5, 950) },
];

/** The analysis §3.2 table, verbatim (today 2026-10-04, g = 5). */
export const TABLE_3_2 = [
  [1, 900, 10800, 3600, 7200, 4, 6, 2, 3, 2700, 0, '2026-08-15', 'Late'],
  [2, 900, 10800, 7200, 3600, 8, 8, 0, 1, 900, 0, '2026-10-10', 'Regular'],
  [3, 950, 19000, 9500, 9500, 10, 10, 0, 1, 950, 0, '2026-10-01', 'Regular'],
  [4, 833.33, 10000, 10000, 0, 12, 12, 0, 0, 0, 0, null, 'Paid'],
  [5, 900, 10800, 1800, 9000, 2, 4, 2, 3, 2700, 0, '2026-08-05', 'Late'],
  [6, 950, 19000, 0, 19000, 0, 0, 0, 1, 950, 0, '2026-10-25', 'Regular'],
  [7, 833.33, 10000, 0, 10000, 0, 0, 0, 0, 0, 0, '2026-11-15', 'NotStarted'],
  [8, 900, 10800, 5400, 5400, 6, 9, 3, 4, 3600, 0, '2026-07-01', 'Late'],
  [9, 900, 10800, 7200, 3600, 8, 7, 0, 0, 0, 900, '2026-11-20', 'Regular'],
  [10, 950, 19000, 4750, 14250, 5, 5, 0, 1, 950, 0, '2026-10-10', 'Regular'],
];
export const TABLE_COLUMNS = ['no', 'n', 'net', 's', 't', 'q', 'v', 'w', 'x', 'y', 'z', 'aa', 'status'];

/** The mirror's input for prototype loan `l` as of `today`: S and Z from the payments dated on or before today. */
export function mirrorInput(l, today) {
  const ty = TYPES[l.t];
  const paid = l.pay.filter(([d]) => d <= today);
  const month = today.slice(0, 7);
  return {
    p: l.ov ?? l.reg, m: ty.m, value: ty.value, rate: ty.rate, status: 'Active',
    collected: round2(paid.reduce((a, [, x]) => a + x, 0)),
    paidThisMonth: round2(paid.filter(([d]) => d.slice(0, 7) === month).reduce((a, [, x]) => a + x, 0)),
  };
}

export function row(l, today, grace) {
  const r = compute(mirrorInput(l, today), today, grace);
  return [l.no, r.n, r.net, r.s, r.t, r.q, r.v, r.w, r.x, r.y, r.z, r.aa, r.status];
}

/** Anchors the mirror to the spec: every cell of §3.2 at today = 2026-10-04, g = 5. Returns the mismatches (none = ok). */
export function checkAgainstTable() {
  const out = [];
  for (const expected of TABLE_3_2) {
    const got = row(LOANS[expected[0] - 1], '2026-10-04', 5);
    expected.forEach((cell, i) => { if (got[i] !== cell) out.push(`loan ${expected[0]} ${TABLE_COLUMNS[i]}: mirror ${got[i]} ≠ table ${cell}`); });
  }
  return out;
}
