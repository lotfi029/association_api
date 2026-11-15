// KV2-K5 proofs - planning: meal plans (auto-create, target, history), operational plans (approve, edit, cancel, missed reason),
// the §8 figures through the one calculator, D7 (the plan-end job, driven by the Development-only route), late production,
// the schedule, and the dev route answering 404 under Production. BRD §8.4 steps 1-6 with dates relative to today.
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { suite } from '../proofs/lib.mjs';
import { acceptanceMeals, addDays, api, eq, expectError, log, ok, sql1, world } from './kv2lib.mjs';

const figures = async (admin, mealPlanId) => (await api('GET', `/api/kitchen/meal-plans/${mealPlanId}`, admin)).mealPlan.figures;
const row = (f) => `${f.target ?? '—'}|${f.plannedTotal}|${f.actual}|${f.unplanned}|${f.open}|${f.missed}`;
const plan = (admin, id) => api('GET', `/api/kitchen/operational-plans/${id}`, admin);
const produce = (admin, body) => api('POST', '/api/kitchen/dev/production', admin, { lineId: null, operationalPlanId: null, plannedDate: null, ...body });
const planEnd = async (admin, asOf) => (await api('POST', `/api/kitchen/dev/jobs/plan-end?asOf=${asOf}`, admin)).changed;

export default async function k5(admin) {
  const s = suite('kv2-k5');
  const w = await world(admin);
  const m = await acceptanceMeals(admin, w);
  const meal = m.riceChicken.id;
  let mp;
  let a;
  let b;
  let lineA;

  await s.proof('K5.0', 'an operational plan auto-creates its meal plan (MP-2, no target, AutoAdded); a second meal plan for the meal is 409', async () => {
    const soup = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: m.lentilSoup.id, nameAr: 'KPROOF خطة شوربة', plannedQty: 100, fromDate: addDays(1), toDate: addDays(5), description: null,
    })).id;
    const p = await plan(admin, soup);
    const h = await api('GET', `/api/kitchen/meal-plans/${p.plan.mealPlanId}/history`, admin);
    log(`  ${p.plan.number}: meal plan ${p.plan.mealPlanId} history ${h.map((x) => x.action).join(',')}`);
    ok(/^KOP_\d{6}$/.test(p.plan.number), 'KOP_ number');
    eq(`${p.plan.status}|${h[0].action}|${(await figures(admin, p.plan.mealPlanId)).target ?? 'none'}`, 'Draft|AutoAdded|none', 'auto meal plan');
    await expectError('POST', '/api/kitchen/meal-plans', admin, { seasonId: w.season, mealId: m.lentilSoup.id, target: 10, notes: null }, 409, 'MealPlan.Exists');
  });

  await s.proof('K5.1', '§8.4 step 1: target 10,000; plan A 3,000 (today-20 … today-11), a linked line produces 2,000 → 10000|3000|2000|0|1000|0', async () => {
    mp = (await api('POST', '/api/kitchen/meal-plans', admin, { seasonId: w.season, mealId: meal, target: 10000, notes: 'KPROOF' })).id;
    a = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: meal, nameAr: 'KPROOF الخطة أ', plannedQty: 3000, fromDate: addDays(-20), toDate: addDays(-11), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${a}/approve`, admin, {});
    lineA = (await produce(admin, { seasonId: w.season, mealId: meal, operationalPlanId: a, servings: 2000, plannedDate: addDays(-15) })).lineId;
    const p = await plan(admin, a);
    log(`  A ${p.plan.number} ${p.plan.status} ${JSON.stringify(p.plan.figures)}; meal plan ${row(await figures(admin, mp))}`);
    eq(p.plan.mealPlanId, mp, 'A under the meal plan');
    eq(`${p.plan.status}|${p.plan.figures.actual}|${p.plan.figures.open}`, 'InProgress|2000|1000', 'plan A');
    eq(row(await figures(admin, mp)), '10000|3000|2000|0|1000|0', 'step 1');
  });

  await s.proof('K5.2', '§8.4 step 2: plan B 2,000 (today-10 … today-1) → 10000|5000|2000|0|3000|0', async () => {
    b = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: meal, nameAr: 'KPROOF الخطة ب', plannedQty: 2000, fromDate: addDays(-10), toDate: addDays(-1), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${b}/approve`, admin, {});
    eq(row(await figures(admin, mp)), '10000|5000|2000|0|3000|0', 'step 2');
  });

  await s.proof('K5.3', '§8.4 step 3: a line with no plan produces 500 → 10000|5000|2500|500|3000|0', async () => {
    await produce(admin, { seasonId: w.season, mealId: meal, servings: 500, plannedDate: addDays(-9) });
    const f = await figures(admin, mp);
    eq(row(f), '10000|5000|2500|500|3000|0', 'step 3');
    eq(`${f.committed}|${f.remainingTarget}|${f.remainingUnplanned}`, '5500|7500|4500', 'committed / remaining');
  });

  await s.proof('K5.4', '§8.4 step 4 (D7): the plan-end job as of the day after A\'s end → A Closed, missed 1,000 «انتهت المدة»; rerun changes nothing', async () => {
    const changed = await planEnd(admin, addDays(-10));
    const again = await planEnd(admin, addDays(-10));
    const p = await plan(admin, a);
    const f = await figures(admin, mp);
    log(`  job changed ${changed}, rerun ${again}; A ${p.plan.status} missed ${p.plan.figures.missed} reason ${p.plan.missedReason}; ${row(f)} byReason ${JSON.stringify(f.missedByReason)}`);
    ok(changed >= 1, 'the job ended A');
    eq(again, 0, 'idempotent');
    eq(`${p.plan.status}|${p.plan.figures.missed}|${p.plan.missedReason}|${p.plan.endedOn}`, `Closed|1000|PeriodEnded|${addDays(-10)}`, 'A closed');
    eq(row(f), '10000|5000|2500|500|2000|1000', 'step 4');
    eq(sql1(`select "Note" from kit."OperationalPlanHistory" where "PlanId"='${a}' and "ToStatus"=5`), 'انتهت مدة الخطة', 'history note');
    eq((await plan(admin, b)).plan.status, 'Approved', 'B untouched (its end has not passed as of that day)');
    await expectError('PUT', `/api/kitchen/operational-plans/${a}`, admin, { nameAr: 'x', plannedQty: 3000, fromDate: addDays(-20), toDate: addDays(-11), description: null }, 409, 'Plan.NotEditable');
  });

  await s.proof('K5.5', '§8.4 step 5: a B line produces 2,600 (over plan 600, normal) → B InProgress, still open until its end; job as of today → B Completed; 10000|5000|5100|500|0|1000', async () => {
    await produce(admin, { seasonId: w.season, mealId: meal, operationalPlanId: b, servings: 2600, plannedDate: addDays(-5) });
    const before = await plan(admin, b);
    eq(`${before.plan.status}|${before.plan.figures.overPlan}|${before.plan.figures.open}`, 'InProgress|600|0', 'B reached its quantity early - stays InProgress (OP-7)');
    await planEnd(admin, addDays(0));
    const p = await plan(admin, b);
    eq(`${p.plan.status}|${p.plan.figures.missed}|${p.plan.figures.executionPercent}`, 'Completed|0|130', 'B completed');
    eq(row(await figures(admin, mp)), '10000|5000|5100|500|0|1000', 'step 5');
  });

  await s.proof('K5.6', '§8.4 step 6 (D3): target lowered to 4,000 with a reason → over target 1,100, a warning only; no reason → 400; history kept', async () => {
    await expectError('PUT', `/api/kitchen/meal-plans/${mp}/target`, admin, { target: 4000, reason: '' }, 400);
    await api('PUT', `/api/kitchen/meal-plans/${mp}/target`, admin, { target: 4000, reason: 'KPROOF تقليل المستهدف' });
    const f = await figures(admin, mp);
    log(`  ${row(f)} overTarget ${f.overTarget} achievement ${f.achievementPercent}% below ${f.targetBelowActual}`);
    eq(row(f), '4000|5000|5100|500|0|1000', 'step 6');
    eq(`${f.overTarget}|${f.targetBelowActual}|${f.remainingTarget}`, '1100|true|0', 'over target');
    const h = await api('GET', `/api/kitchen/meal-plans/${mp}/history`, admin);
    eq(h.map((x) => `${x.action}:${x.oldTarget ?? ''}>${x.newTarget ?? ''}`).join(','), 'Added:>10000,TargetChanged:10000>4000', 'meal plan history');
  });

  await s.proof('K5.7', 'late production (OP-7): a run of A\'s line after its end brings A to 3,000 → Completed, missed 0; the missed reason is then refused', async () => {
    await api('PUT', `/api/kitchen/operational-plans/${a}/missed-reason`, admin, { reason: 'MaterialsShortage', text: 'KPROOF نقص أرز' });
    const annotated = await plan(admin, a);
    eq(`${annotated.plan.missedReason}|${annotated.plan.missedReasonText}`, 'MaterialsShortage|KPROOF نقص أرز', 'reason category on a Closed plan (§8.3)');
    await produce(admin, { seasonId: w.season, mealId: meal, lineId: lineA, servings: 1000 });
    const p = await plan(admin, a);
    log(`  A ${p.plan.status} actual ${p.plan.figures.actual} missed ${p.plan.figures.missed}`);
    eq(`${p.plan.status}|${p.plan.figures.actual}|${p.plan.figures.missed}|${p.plan.missedReason}`, 'Completed|3000|0|null', 'A completed by late production');
    eq(row(await figures(admin, mp)), '4000|5000|6100|500|0|0', 'meal plan after late production');
    await expectError('PUT', `/api/kitchen/operational-plans/${a}/missed-reason`, admin, { reason: 'Other', text: null }, 409, 'Plan.MissedReasonNotAllowed');
  });

  await s.proof('K5.8', 'cancel (OP-8): produced stays, the rest missed «Cancelled»; edit rules: InProgress = dates only; schedule lists lines by date', async () => {
    const c = (await api('POST', '/api/kitchen/operational-plans', admin, {
      seasonId: w.season, mealId: meal, nameAr: 'KPROOF الخطة ج', plannedQty: 1000, fromDate: addDays(0), toDate: addDays(10), description: null,
    })).id;
    await api('POST', `/api/kitchen/operational-plans/${c}/approve`, admin, {});
    await produce(admin, { seasonId: w.season, mealId: meal, operationalPlanId: c, servings: 400, plannedDate: addDays(1) });
    await expectError('PUT', `/api/kitchen/operational-plans/${c}`, admin, { nameAr: 'ج', plannedQty: 900, fromDate: addDays(0), toDate: addDays(10), description: null }, 409, 'Plan.QuantityLocked');
    await api('PUT', `/api/kitchen/operational-plans/${c}`, admin, { nameAr: 'KPROOF الخطة ج', plannedQty: 1000, fromDate: addDays(0), toDate: addDays(12), description: null });
    await expectError('POST', `/api/kitchen/operational-plans/${c}/cancel`, admin, { reason: '' }, 400);
    await api('POST', `/api/kitchen/operational-plans/${c}/cancel`, admin, { reason: 'KPROOF توقف التمويل' });
    const p = await plan(admin, c);
    eq(`${p.plan.status}|${p.plan.figures.actual}|${p.plan.figures.missed}|${p.plan.missedReason}|${p.plan.toDate}`, `Cancelled|400|600|Cancelled|${addDays(12)}`, 'cancelled');
    const sched = await api('GET', `/api/kitchen/schedule?kitchenId=${w.kitchenId}&from=${addDays(-30)}&to=${addDays(30)}`, admin);
    log(`  schedule: ${sched.map((x) => `${x.plannedDate} ${x.number} ${x.producedServings}/${x.plannedServings} ${x.operationalPlanNumber ?? '-'}`).join('; ')}`);
    eq(sched.length, 4, 'four lines in the schedule (A, unplanned, B, C)');
    ok(sched.every((x, i) => i === 0 || sched[i - 1].plannedDate <= x.plannedDate), 'ordered by date');
    const season = await api('GET', `/api/kitchen/seasons/${w.season}/planning`, admin);
    log(`  season totals ${JSON.stringify(season.totals)}, meal plans ${season.mealPlans.length}`);
    eq(`${season.totals.actual}|${season.totals.missed}|${season.mealPlans.length}`, '6500|600|2', 'season totals = sums of the meal plans');
  });

  await s.proof('K5.9', 'D7 dev route: mapped only in Development - the same route answers 404 under ASPNETCORE_ENVIRONMENT=Production', async () => {
    const probe = fileURLToPath(new URL('./prod-probe.sh', import.meta.url));
    const status = execFileSync('bash', [probe, `/api/kitchen/dev/jobs/plan-end?asOf=${addDays(0)}`, admin], { encoding: 'utf8' }).trim();
    log(`  Production instance: POST /api/kitchen/dev/jobs/plan-end -> ${status}`);
    eq(status, '404', 'not mapped in Production');
  });

  return s.results;
}
