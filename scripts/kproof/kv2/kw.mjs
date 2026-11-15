// KW2 API follow-ups (the kitchen web plan): AF-K1 the sponsor's kitchen summary, AF-K2 the delivery proof (MD-8), AF-K4 the
// extras badge and the unknown-status 400, and the lines list the «بنود الإنتاج» page reads. Each was first run against the API before the follow-ups.
//   node scripts/kproof/kv2/run.mjs kw
import { suite, userToken } from '../proofs/lib.mjs';
import { roleOnlyUser, supplier } from '../inv3/inv3lib.mjs';
import { existsSync, renameSync } from 'node:fs';
import { join } from 'node:path';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, world } from './kv2lib.mjs';

const BASE = process.env.AMS_API_URL ?? 'http://localhost:5280';
const hoursAgo = (h) => new Date(Date.now() - h * 3600_000).toISOString();
const PNG = Buffer.from('89504e470d0a1a0a0000000d49484452000000010000000108060000001f15c4890000000d49444154789c6360000002000154a24f5f0000000049454e44ae426082', 'hex');

async function upload(token, id, name, bytes) {
  const form = new FormData();
  form.append('file', new Blob([bytes]), name);
  const r = await fetch(`${BASE}/api/kitchen/meal-distributions/${id}/proof`, { method: 'PUT', headers: { Authorization: `Bearer ${token}` }, body: form });
  return { status: r.status, body: r.status === 204 ? null : await r.json().catch(() => ({})) };
}

export default async function kw(admin) {
  const s = suite('kv2-kw');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const donor = await supplier(admin, false);
  let line;
  let proofDistribution;

  await s.proof('KW.1', 'AF-K1: a sponsored line and a season sponsor show on GET /api/kitchen/reports/sponsors/{supplierId}; a Cook sees no pledge', async () => {
    const q = (await api('POST', '/api/kitchen/production-requests', admin, {
      kitchenId: w.kitchenId, seasonId: null, sponsorSupplierId: donor, requestedOn: null, periodFrom: null, periodTo: null, responsibleEmployeeId: null, notes: 'KPROOF KW',
      lines: [{ mealId: m.lentilSoup.id, servings: 40, plannedDate: addDays(0), sponsorSupplierId: null, operationalPlanId: null, recipeVersionId: null }],
    })).id;
    await api('POST', `/api/kitchen/production-requests/${q}/approve`, admin, {});
    line = (await api('GET', `/api/kitchen/production-requests/${q}`, admin)).lines[0].id;
    const mr = await api('POST', `/api/kitchen/production-lines/${line}/request-materials`, admin, { sourceWarehouseId: w.main, purchase: false, requestedDeliveryDate: null, notes: null });
    await api('POST', `/api/inventory/stock-transfers/${mr.transferDocumentId}/dispatch`, admin, {});
    await api('POST', `/api/kitchen/transfers/${mr.transferDocumentId}/receive`, admin, { lines: null, shortfallReason: null });
    await api('POST', '/api/kitchen/production-runs', admin, { lineId: line, runDate: null, startAtUtc: hoursAgo(3), endAtUtc: hoursAgo(2), servings: 30, ingredients: null, notes: null });
    const before = (await api('GET', `/api/kitchen/seasons/${w.season}/sponsors`, admin)).some((x) => x.supplierId === donor);
    if (!before) await api('POST', `/api/kitchen/seasons/${w.season}/sponsors`, admin, { supplierId: donor, role: 'Meals', contributionAr: 'KPROOF وجبات', pledgedAmount: 1500, notes: null }, [200, 201]);
    const sum = await api('GET', `/api/kitchen/reports/sponsors/${donor}`, admin);
    log(`  totals ${JSON.stringify(sum.totals)}; latest ${sum.lines[0]?.number} ${sum.lines[0]?.producedServings}/${sum.lines[0]?.plannedServings}; seasons ${sum.seasons.length}`);
    ok(sum.lines.some((l) => l.lineId === line && l.producedServings === 30 && l.mealNameAr && l.kitchenNameAr), 'the sponsored line with names');
    ok(sum.totals.lineCount >= 1 && sum.totals.producedServings >= 30, 'totals');
    const mine = sum.seasons.find((x) => x.seasonId === w.season);
    ok(mine && mine.pledgedAmount !== null && mine.seasonNameAr, 'the season sponsor, pledge visible to Admin');
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
    if (!(await api('GET', `/api/kitchens/${w.kitchenId}/staff`, admin)).some((x) => x.employeeId === cook.id)) {
      await api('POST', `/api/kitchens/${w.kitchenId}/staff`, admin, { employeeId: cook.id }, [204]);
    }
    const cs = await api('GET', `/api/kitchen/reports/sponsors/${donor}`, await userToken(admin, cook));
    log(`  Cook: lines ${cs.lines === null ? 'null' : cs.lines.length}; seasons ${cs.seasons === null ? 'null' : cs.seasons.length}; pledges ${cs.seasons?.map((x) => x.pledgedAmount).join(',')}`);
    ok(cs.seasons?.some((x) => x.seasonId === w.season), 'the Cook (staffed on this kitchen) sees the season sponsor');
    ok(cs.seasons.every((x) => x.pledgedAmount === null), 'no pledge without Kitchen.Costing.View');
  });

  await s.proof('KW.2', 'AF-K2 (MD-8): a proof is refused on a draft (409), refused as a renamed file (400), stored once dispatched and read back byte for byte', async () => {
    const d = (await api('POST', '/api/kitchen/meal-distributions', admin, {
      kitchenId: w.kitchenId, seasonId: null, method: 'Direct', destinationId: null, recipientNote: 'KPROOF KW دليل', plannedDate: addDays(0), mode: 'Bulk',
      lines: [{ mealId: m.lentilSoup.id, familyId: null, quantity: 5, overrideBatchId: null }],
    })).id;
    proofDistribution = d;
    const draft = await upload(admin, d, 'proof.png', PNG);
    eq(`${draft.status} ${draft.body.title}`, '409 MealDistribution.ProofNotAllowed', 'draft');
    await api('POST', `/api/kitchen/meal-distributions/${d}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/dispatch`, admin, {});
    const fake = await upload(admin, d, 'proof.png', Buffer.from('MZ not an image'));
    eq(`${fake.status} ${fake.body.title}`, '400 MealDistribution.ProofInvalid', 'renamed file');
    const good = await upload(admin, d, 'استلام.png', PNG);
    eq(good.status, 204, 'stored');
    const r = await fetch(`${BASE}/api/kitchen/meal-distributions/${d}/proof`, { headers: { Authorization: `Bearer ${admin}` } });
    const bytes = Buffer.from(await r.arrayBuffer());
    log(`  GET proof -> ${r.status} ${r.headers.get('content-type')} ${bytes.length} bytes`);
    ok(r.status === 200 && bytes.equals(PNG), 'the same bytes back');
    const detail = await api('GET', `/api/kitchen/meal-distributions/${d}`, admin);
    eq(detail.proofFileName, 'استلام.png', 'the detail names the proof');
  });

  await s.proof('KW.3', 'AF-K4: the extras badge counts pending extras for an approver (never the caller\'s own) and the caller\'s own pending; an unknown status is 400 (existing validator)', async () => {
    const before = await api('GET', '/api/kitchen/extras/badge', admin);
    const x = await api('POST', '/api/kitchen/extras', admin, { lineId: line, itemId: w.items.chicken, quantity: 10, kind: 'RecipeIncrease', reasonCategory: 'MoreBeneficiaries', reasonText: 'KPROOF KW شارة', charge: 'Production' });
    const after = await api('GET', '/api/kitchen/extras/badge', admin);
    log(`  Admin badge before ${JSON.stringify(before)} after ${JSON.stringify(after)}`);
    eq(after.pendingMine, before.pendingMine + 1, 'own pending +1');
    eq(after.pendingApproval, before.pendingApproval, 'own request never in the approval count');
    const xid = x.id ?? x;
    if (x.status === 'PendingApproval') {
      eq((await api('GET', `/api/kitchen/extras/${xid}`, admin)).cancellable, true, 'a pending extra is cancellable');
      const approver = await roleOnlyUser(admin, 'FinanceManager', 'kv2fm');
      await api('POST', `/api/kitchen/extras/${xid}/approve`, await userToken(admin, approver), { note: null }, [200, 204]);
    }
    eq((await api('GET', `/api/kitchen/extras/${xid}`, admin)).cancellable, false, 'an approved extra on a line that has run is not (the API refuses it)');
    await expectError('POST', `/api/kitchen/extras/${xid}/cancel`, admin, { reason: 'KPROOF KW' }, 409, 'Extra.AlreadyInUse');
    const r = await fetch(`${BASE}/api/kitchen/extras?status=Nope`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(r.status, 400, 'an unknown status is refused by the list validator');
  });

  await s.proof('KW.4', 'the lines list: GET /api/kitchen/production-lines filters by kitchen and status, newest planned first; a Cook gets no estimates', async () => {
    const all = await api('GET', `/api/kitchen/production-lines?kitchenId=${w.kitchenId}`, admin);
    const partial = await api('GET', `/api/kitchen/production-lines?kitchenId=${w.kitchenId}&status=PartiallyProduced`, admin);
    log(`  ${all.length} lines; PartiallyProduced ${partial.length}; first ${all[0]?.number} ${all[0]?.plannedDate}`);
    ok(all.some((l) => l.id === line), 'the KW.1 line is listed');
    ok(partial.every((l) => l.status === 'PartiallyProduced') && partial.some((l) => l.id === line), 'status filter');
    ok(all.every((l, i) => i === 0 || all[i - 1].plannedDate >= l.plannedDate), 'newest planned first');
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
    const rows = await api('GET', `/api/kitchen/production-lines?kitchenId=${w.kitchenId}`, await userToken(admin, cook));
    ok(rows.some((l) => l.id === line), 'the Cook (staffed here) sees the line');
    ok(rows.every((l) => l.estCost === null && l.estPerServing === null), 'no estimates without Kitchen.Costing.View');
    const r = await fetch(`${BASE}/api/kitchen/production-lines?kitchenId=${w.kitchenId}`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(Number(r.headers.get('x-total-count')), all.length, 'X-Total-Count = the matching lines (under the 500 cap here)');
  });

  await s.proof('KW.5', 'a Cook (Kitchen.Meals.View, no Inventory.Products.View) reads an item\'s units and the unit list; the products lookup carries the stock unit', async () => {
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cook');
    const token = await userToken(admin, cook);
    const uoms = await api('GET', `/api/inventory/items/${w.items.lentils}/uoms`, token);
    const units = await api('GET', '/api/inventory/uoms', token);
    const found = await api('GET', `/api/kitchen/lookups/products?ids=${w.items.lentils}`, admin);
    log(`  Cook: item units ${uoms.length}, unit list ${units.length}; lookup stockUomId ${found[0]?.stockUomId ? 'set' : 'missing'} isTemplate ${found[0]?.isTemplate}`);
    ok(uoms.length >= 1 && units.length >= 1, 'both reads answer 200 to the Cook');
    ok(found[0]?.stockUomId && found[0].isTemplate === false, 'lookup fields');
  });

  await s.proof('KW.6', 'an operational plan edit writes an Arabic history note with dd/MM/yyyy dates (no ISO date)', async () => {
    const id = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.lentilSoup.id, nameAr: 'KPROOF خطة KW', plannedQty: 30, fromDate: addDays(1), toDate: addDays(5), description: null,
    })).id;
    await api('PUT', `/api/kitchen/operational-plans/${id}`, admin, { nameAr: 'KPROOF خطة KW', plannedQty: 40, fromDate: addDays(1), toDate: addDays(6), description: null }, [200, 204]);
    const notes = (await api('GET', `/api/kitchen/operational-plans/${id}/history`, admin)).map((h) => h.note).filter(Boolean);
    log(`  notes: ${notes.join(' | ')}`);
    ok(notes.some((n) => n.startsWith('عُدّلت: 40 حصة')), 'the edit note');
    ok(notes.every((n) => !/\d{4}-\d{2}-\d{2}/.test(n)) && notes.some((n) => /\d{2}\/\d{2}\/\d{4}/.test(n)), 'dd/MM/yyyy, no ISO');
  });

  await s.proof('KW.7', 'review fix: the sponsor summary\'s distributed servings leave out waste (MB-8, RP-8\'s rule); an unknown supplier is 404', async () => {
    const batch = await sql1(`select "Id" from kit."MealBatches" where "SponsorSupplierId"='${donor}' and "RemainingQty" > 2 order by "ProducedAtUtc" desc limit 1`);
    await api('POST', '/api/kitchen/meal-waste', admin, { mealBatchId: batch, quantity: 2, reason: 'Spoiled', notes: 'KPROOF KW هدر' }, [200, 201]);
    const expected = Number(await sql1(`select coalesce(sum(b."ProducedQty" - b."RemainingQty" - coalesce((select sum(w."Quantity") from kit."MealWaste" w where w."MealBatchId" = b."Id"), 0)), 0)
      from kit."MealBatches" b where b."SponsorSupplierId"='${donor}'`));
    const wasted = Number(await sql1(`select coalesce(sum(w."Quantity"),0) from kit."MealWaste" w join kit."MealBatches" b on b."Id"=w."MealBatchId" where b."SponsorSupplierId"='${donor}'`));
    const sum = await api('GET', `/api/kitchen/reports/sponsors/${donor}`, admin);
    log(`  distributed ${sum.totals.servingsDistributed}; expected (produced - remaining - wasted) ${expected}; wasted ${wasted}`);
    ok(wasted > 0, 'the donor has waste');
    eq(sum.totals.servingsDistributed, expected, 'distributed leaves out waste');
    const r = await fetch(`${BASE}/api/kitchen/reports/sponsors/00000000-0000-0000-0000-00000000abcd`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(`${r.status} ${(await r.json()).title}`, '404 Supplier.NotFound', 'unknown supplier');
  });

  await s.proof('KW.8', 'review fix: a body over 10 MB is refused (400) by the shared upload cap before the route runs, so no state leaks; a proof whose file is gone from disk is 404, never a 500', async () => {
    const d = (await api('POST', '/api/kitchen/meal-distributions', admin, {
      kitchenId: w.kitchenId, seasonId: null, method: 'Direct', destinationId: null, recipientNote: 'KPROOF KW كبير', plannedDate: addDays(0), mode: 'Bulk',
      lines: [{ mealId: m.lentilSoup.id, familyId: null, quantity: 2, overrideBatchId: null }],
    })).id;
    const big = Buffer.concat([PNG, Buffer.alloc(10 * 1024 * 1024 + 10)]);
    const draft = await upload(admin, d, 'big.png', big);
    eq(draft.status, 400, 'oversize (FormOptions.MultipartBodyLengthLimit, the same for every upload)');
    await api('POST', `/api/kitchen/meal-distributions/${d}/approve`, admin, {});
    await api('POST', `/api/kitchen/meal-distributions/${d}/dispatch`, admin, {});
    eq((await upload(admin, d, 'p.png', PNG)).status, 204, 'stored');
    const fileId = await sql1(`select "ProofFileId" from kit."MealDistributions" where "Id"='${d}'`);
    const root = process.env.FileStorage__RootPath ?? '/root/ams-uploads';
    const path = join(root, 'Kitchen', 'MealDistribution', d, `${fileId}.png`);
    ok(existsSync(path), `the file is on disk (${path})`);
    renameSync(path, `${path}.aside`); // moved aside, put back below (this proof's own KPROOF file)
    try {
      const r = await fetch(`${BASE}/api/kitchen/meal-distributions/${d}/proof`, { headers: { Authorization: `Bearer ${admin}` } });
      eq(`${r.status} ${(await r.json().catch(() => ({}))).title}`, '404 MealDistribution.ProofNotFound', 'missing file');
    } finally {
      renameSync(`${path}.aside`, path);
    }
  });

  await s.proof('KW.9', 'second kitchen: a Cook staffed only on another kitchen sees none of this kitchen\'s sponsored lines, seasons, lines or delivery proof', async () => {
    const other = (await api('POST', '/api/kitchens', admin, { nameAr: `KPROOF مطبخ آخر KW ${w.t}`, location: null })).id;
    const cook = await roleOnlyUser(admin, 'Cook', 'kv2cookother');
    const staffed = sql1(`select string_agg("KitchenId"::text, ',') from kit."KitchenStaff" where "EmployeeId"='${cook.id}'`) || '';
    ok(!staffed.includes(w.kitchenId), 'the other Cook is not staffed on the KW kitchen');
    await api('POST', `/api/kitchens/${other}/staff`, admin, { employeeId: cook.id }, [204]);
    const token = await userToken(admin, cook);
    const sum = await api('GET', `/api/kitchen/reports/sponsors/${donor}`, token);
    log(`  other Cook: sponsor lines ${sum.lines?.length}, seasons ${sum.seasons?.length}, distributed ${sum.totals?.servingsDistributed}`);
    ok(!(sum.lines ?? []).some((l) => l.lineId === line), 'no sponsored line of the other kitchen');
    ok(!(sum.seasons ?? []).some((x) => x.seasonId === w.season), 'no season sponsor of the other kitchen');
    eq(sum.totals?.servingsDistributed ?? 0, 0, 'no servings of the other kitchen in the totals');
    const lines = await api('GET', `/api/kitchen/production-lines?kitchenId=${w.kitchenId}`, token);
    eq(lines.length, 0, 'the lines list filtered to the other kitchen is empty');
    ok(!(await api('GET', '/api/kitchen/production-lines', token)).some((l) => l.id === line), 'the unfiltered list leaves it out');
    const get = await fetch(`${BASE}/api/kitchen/meal-distributions/${proofDistribution}/proof`, { headers: { Authorization: `Bearer ${token}` } });
    eq(get.status, 404, 'the other kitchen\'s proof is 404 (download)');
    const badge = await api('GET', '/api/kitchen/extras/badge', token);
    eq(`${badge.pendingApproval}/${badge.pendingMine}`, '0/0', 'no approval count for a Cook, none of their own');
  });

  return s.results;
}
