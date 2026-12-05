// KL (the combined kitchen plan, 2026-12-05): extras without approval (A1), the line card's estimated / current / actual cost,
// units and notes, the add-line preview (A2), the line PO request (A3), the home by period (A4), kitchen warehouses (A6).
//   node scripts/kproof/kv2/run.mjs kl
// Stock figures are read back from psql, never from the API's echo.
import { suite } from '../proofs/lib.mjs';
import { addDays, api, eq, ok, opening, sql1 } from './kv2lib.mjs';
import { pnkWorld } from './pnk.mjs';

const newLine = (admin, mealId, servings, extra = {}) => api('POST', '/api/kitchen/production-lines', admin, {
  mealId, servings, plannedDate: addDays(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, ...extra,
});
const lineId = (r) => r.id ?? r;

export default async function kl(admin) {
  const s = suite('kv2-kl');
  const w = await pnkWorld(admin);
  const { items: i, meals: m } = w;

  await s.proof('KL.2a', 'the add-line preview: needed per ingredient = recipe × servings, balances of the store and the chosen warehouse, money', async () => {
    await opening(admin, w.store, [[i.rice, 5, 30]]);
    const p = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100&warehouseId=${w.main}`, admin);
    eq(p.items.length, 4, 'four ingredients');
    const rice = p.items.find((x) => x.itemId === i.rice);
    eq(Number(rice.needed), 15, 'rice 0.15 × 100');
    eq(Number(rice.inWarehouse), 100, 'rice in the main warehouse');
    ok(rice.unitNameAr, 'the unit name is given');
    ok(rice.enough, 'rice is enough');
    eq(Number(rice.inStore) >= 5, true, 'rice in the kitchen store');
    eq(Number(rice.unitPrice), 30, 'the price is the kitchen store rate (KD-8)');
    eq(Number(rice.value), 450, 'value = 15 × 30');
    ok(Number(p.estimatedTotal) >= 450, 'the total includes the priced items');
    const many = await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=100000&warehouseId=${w.main}`, admin);
    eq(many.allEnough, false, 'a large line is not covered');
    await api('GET', `/api/kitchen/production-lines/preview?mealId=${m.riceChicken.id}&servings=0`, admin, undefined, [400]);
  });

  await s.proof('KL.2b', 'a line keeps its notes (500 at most) and they can be changed after approval', async () => {
    const id = lineId(await newLine(admin, m.lentilSoup.id, 10, { fundId: w.general, warehouseId: w.main, notes: 'KPROOF ملاحظة أولى' }));
    eq(sql1(`select "Notes" from kit."ProductionLines" where "Id"='${id}'`), 'KPROOF ملاحظة أولى', 'notes stored');
    await api('POST', `/api/kitchen/production-lines/${id}/approve`, admin, {});
    await api('PUT', `/api/kitchen/production-lines/${id}`, admin, { servings: 10, plannedDate: addDays(1), recipeVersionId: null, notes: 'KPROOF ملاحظة ثانية', setNotes: true }, [204]);
    eq(sql1(`select "Notes" from kit."ProductionLines" where "Id"='${id}'`), 'KPROOF ملاحظة ثانية', 'notes changed on an approved line');
    await api('PUT', `/api/kitchen/production-lines/${id}`, admin, { servings: 10, plannedDate: addDays(1), recipeVersionId: null, notes: 'x'.repeat(501), setNotes: true }, [400]);
    const card = await api('GET', `/api/kitchen/production-lines/${id}/card`, admin);
    ok(card.materials.every((x) => x.unitNameAr && x.status), 'every material has its unit and status');
    ok(Array.isArray(card.cost.parts) && card.cost.parts.length === 3, 'the cost has three parts (recipe, extras, other)');
    ok(card.cost.currentCost !== null, 'the current cost is given');
  });

  return s.results;
}
