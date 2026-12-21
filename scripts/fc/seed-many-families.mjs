// RD2 (redesign v2, owner revision S6b): N synthetic families THROUGH THE API, idempotent by name prefix (a rerun only
// adds the missing ones). Spread over governorates / centres / villages, priorities, 1-3 case types, statuses, people,
// income and expense lines (some net negative, some none), and need lines (open, waiting, medical). KPROOF-RD2 names,
// fresh synthetic national ids; nothing is committed as data, nothing is deleted (BR-007).
//
//   AMS_KPROOF_CONFIRM=ams_modular node scripts/fc/seed-many-families.mjs [N=2000] [concurrency=6]
import { request, adminToken, freshNationalId, log, sql, sql1 } from '../kproof/proofs/lib.mjs';

async function api(method, path, token, body, expected = [200, 201, 204]) {
  const r = await request(method, path, { token, body });
  if (!expected.includes(r.status)) throw new Error(`${method} ${path} -> ${r.status} ${JSON.stringify(r.data).slice(0, 300)}`);
  return r.data;
}

const N = Number(process.argv[2] ?? 2000);
const CONC = Number(process.argv[3] ?? 6);
const PREFIX = 'KPROOF-RD2 أسرة';
const admin = await adminToken();
const pick = (a, i) => a[i % a.length];
const rnd = (n) => Math.floor(Math.random() * n);

// ─── lookups: 2 centres per governorate for the first 6 governorates, 2 villages per centre ─────────────────────────
const govs = sql(`select "Id" from ben."Governorates" where "IsActive" order by "SortOrder" nulls last, "NameAr" limit 6`).split('\n').filter(Boolean);
for (const [gi, g] of govs.entries()) {
  for (let c = 1; c <= 2; c++) {
    const cname = `KPROOF-RD2 مركز ${gi + 1}-${c}`;
    let cid = sql1(`select "Id" from ben."Centers" where "NameAr"='${cname}'`);
    if (!cid) cid = (await api('POST', '/api/centers', admin, { nameAr: cname, sortOrder: c, parentId: g, code: null, isActive: true }, [201])).id;
    for (let v = 1; v <= 2; v++) {
      const vname = `KPROOF-RD2 قرية ${gi + 1}-${c}-${v}`;
      if (!sql1(`select "Id" from ben."Villages" where "NameAr"='${vname}'`))
        await api('POST', '/api/villages', admin, { nameAr: vname, sortOrder: v, parentId: cid, code: null, isActive: true }, [201]);
    }
  }
}
const addr = sql(`select g."Id", c."Id", v."Id" from ben."Villages" v join ben."Centers" c on c."Id"=v."CenterId" join ben."Governorates" g on g."Id"=c."GovernorateId" where v."NameAr" like 'KPROOF-RD2%'`)
  .split('\n').filter(Boolean).map((l) => l.split('|').map((x) => x.trim()));
const allGovs = sql(`select "Id" from ben."Governorates" where "IsActive"`).split('\n').filter(Boolean);
const prios = sql(`select "Id" from ben."BeneficiaryPriorities" where "IsActive"`).split('\n').filter(Boolean);
const cases = sql(`select "Id" from ben."CaseTypes" where "IsActive"`).split('\n').filter(Boolean);
const statuses = sql(`select "Id" from ben."SocialStatuses" where "IsActive"`).split('\n').filter(Boolean);
const incomeTypes = sql(`select "Id" from ben."IncomeTypes" where "IsActive"`).split('\n').filter(Boolean);
const expenseTypes = sql(`select "Id" from ben."ExpenseTypes" where "IsActive"`).split('\n').filter(Boolean);
const ROOT = { medical: '0f1c0205-0000-7000-8000-000001000000', appliances: '0f1c0205-0000-7000-8000-000003000000' };
const node = (r, i = 0, j = 0) => `0f1c0205-0000-7000-8000-0000${r.toString(16).padStart(2, '0')}${i.toString(16).padStart(2, '0')}${j.toString(16).padStart(2, '0')}00`;

const have = Number(sql1(`select count(*) from ben."Families" where "NameAr" like '${PREFIX}%'`));
log(`have ${have} ${PREFIX} families; target ${N}`);
let next = have + 1;
let made = 0;
async function one(i) {
  const name = `${PREFIX} ${String(i).padStart(4, '0')}`;
  const a = i % 5 === 0 ? null : pick(addr, i); // every 5th family: governorate only (no standard address below it)
  const people = rnd(5);
  const member = (k) => ({ fullNameAr: `${name} فرد ${k}`, relation: k % 2 ? pick(['Wife', 'Daughter'], k >> 1) : 'Son', gender: k % 2 ? 'Female' : 'Male',
    nationalId: freshNationalId(k % 2 ? 'Female' : 'Male'), socialStatusId: pick(statuses, k), isOrphan: k === 1 && i % 7 === 0 });
  const body = {
    family: { nameAr: name, phone: null, declaredHouseholdSize: people + 1, address: 'KPROOF-RD2 عنوان', notes: null,
      caseTypeIds: [...new Set([pick(cases, i), pick(cases, i * 3 + 1), ...(i % 4 === 0 ? [pick(cases, i + 2)] : [])])].slice(0, 1 + (i % 3)),
      priorityId: i % 6 === 0 ? null : pick(prios, i), incomeStatusId: null, monthlyIncome: null, incomeSources: null,
      governorateId: a ? a[0] : pick(allGovs, i), centerId: a ? a[1] : null, villageId: a ? a[2] : null },
    head: { fullNameAr: `${name} العائل`, relation: 'Head', gender: 'Male', nationalId: freshNationalId('Male'), socialStatusId: pick(statuses, i) },
    beneficiaries: Array.from({ length: people }, (_, k) => member(k + 1)),
  };
  if (process.env.RD2_DEBUG) console.log(JSON.stringify(body));
  const r = await api('POST', '/api/families', admin, body, [201]);
  const id = r.id;
  if (i % 3 !== 0) { // money: income, and an expense that sometimes exceeds it
    await api('PUT', `/api/families/${id}/incomes`, admin, { lines: [{ beneficiaryId: null, typeId: pick(incomeTypes, i), amount: 500 + rnd(3000), note: null }] }, [200]);
    await api('PUT', `/api/families/${id}/expenses`, admin, { lines: [{ beneficiaryId: null, typeId: pick(expenseTypes, i), amount: 300 + rnd(3500), note: null }] }, [200]);
  }
  // NWF: one need = one item with a type; Finance needs with no account («بيانات ناقصة»). Needs have no Waiting status any more.
  const need = (o) => api('POST', `/api/families/${id}/needs`, admin, { beneficiaryId: null, kind: 'Finance', itemId: null, quantity: null, warehouseId: null, receiverName: null, receiverNationalId: null, receiverPhone: null, periodType: null, amount: null, accountId: null, expenseCategoryId: null, description: null, priority: null, neededBy: null, notes: null, ...o }, [201]).catch(() => null);
  if (i % 4 === 1) await need({ categoryId: node(3, 1), amount: 5000 });
  if (i % 9 === 2) { // medical: for the head (sensitive root)
    const head = (await api('GET', `/api/families/${id}/beneficiaries`, admin)).find((p) => p.isHead)?.id;
    await need({ categoryId: node(1, 2, 2), beneficiaryId: head, amount: 400, description: 'KPROOF-RD2 متابعة' });
  }
  if (i % 10 === 3) await api('POST', `/api/families/${id}/status`, admin, { status: 'Waiting', reason: 'KPROOF-RD2 انتظار' }, [204]).catch(() => null);
  else if (i % 25 === 4) await api('POST', `/api/families/${id}/status`, admin, { status: 'Suspended', reason: 'KPROOF-RD2 إيقاف' }, [204]).catch(() => null);
  made++;
  if (made % 100 === 0) log(`… ${have + made}`);
}
async function worker() { while (next <= N) { const i = next++; try { await one(i); } catch (e) { log(`family ${i}: ${e.message}`); } } }
await Promise.all(Array.from({ length: CONC }, worker));
log(`made ${made}; total ${sql1(`select count(*) from ben."Families" where "NameAr" like '${PREFIX}%'`)}`);
