// LR (plan §15.7): the lending proof world, built through the API (never SQL writes). Committed; the data it creates is not.
// One helper set: it reuses scripts/kproof/proofs/lib.mjs (login, api, psql) and finlib.mjs (expectError).
//
// The world: 2 donors, 2 main warehouses kept by the Storekeeper, households A (head + 1 member), B, C, lendable products
// «كرسي متحرك», «عكاز», «سرير طبي» and an ordinary «بطانية», all tagged KPROOF-LR-<tag>.
import {
  adminToken, api, dayOffset, familyHead, fail, freshNationalId, log, request, roleUser, sql, sql1, today, userToken,
} from '../../../scripts/kproof/proofs/lib.mjs';
import { expectError } from '../../../scripts/kproof/proofs/finlib.mjs';

export { api, expectError, fail, log, request, sql, sql1, today, dayOffset };

export async function world() {
  const tag = `LR${Date.now().toString(36).toUpperCase()}`;
  const admin = await adminToken();
  const sk = roleUser('Storekeeper');
  const im = roleUser('InventoryManager');
  const piece = sql1(`select "Id" from inv."UnitsOfMeasure" where "IsActive" and not "AllowsFractions" order by "CreatedAtUtc" limit 1`);
  const category = sql1(`select "Id" from inv."ProductCategories" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const goods = sql1(`select "Id" from inv."ContributionKinds" where "IsActive" and "RoutesToInventory" order by "CreatedAtUtc" limit 1`);
  const caseType = sql1(`select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1`);
  const governorate = sql1(`select "Id" from ben."Governorates" where "Code"='01'`) || null;
  if (!piece || !category || !goods || !caseType) fail('master data missing (a whole-unit UoM, a category, a goods kind, a case type) - run cloud-kproof-data.sh');

  const wh = async (k) => (await api('POST', '/api/inventory/warehouses', admin, {
    code: `KPR-LR${k}-${tag}`, nameAr: `KPROOF-LR مخزن ${k} ${tag}`, warehouseType: 'Main', address: null, notes: 'KPROOF LR',
  })).id;
  const w1 = await wh(1);
  const w2 = await wh(2);
  for (const w of [w1, w2]) await api('POST', `/api/inventory/warehouses/${w}/keepers`, admin, { employeeId: sk.id });

  const donor = async (name, type) => (await api('POST', '/api/suppliers', admin, {
    nameAr: name, supplierType: type, phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: 'KPROOF LR',
  })).id;
  const d1 = await donor(`KPROOF-LR مؤسسة الخير ${tag}`, 'DonorOrganisation');
  const d2 = await donor(`KPROOF-LR متبرع ${tag}`, 'DonorIndividual');

  const product = async (name) => (await api('POST', '/api/inventory/products', admin, {
    sku: null, nameAr: `KPROOF-LR ${name} ${tag}`, categoryId: category, unitOfMeasureId: piece, isBatchTracked: false, shelfLifeDays: null, description: null,
  })).id;
  const wheelchair = await product('كرسي متحرك');
  const crutch = await product('عكاز');
  const bed = await product('سرير طبي');
  const blanket = await product('بطانية');

  const family = async (name, members = []) => (await api('POST', '/api/families', admin, {
    family: {
      nameAr: name, phone: '01000000000', declaredHouseholdSize: null, address: null, notes: null, caseTypeIds: [caseType], priorityId: null,
      incomeStatusId: null, monthlyIncome: null, incomeSources: null, governorateId: governorate,
    },
    head: familyHead(name),
    beneficiaries: members,
  }, [201])).id;
  const famA = await family(`KPROOF-LR أسرة أ ${tag}`, [{ fullNameAr: `KPROOF-LR ابن أ ${tag}`, relation: 'Son', gender: 'Male', nationalId: freshNationalId('Male') }]);
  const famB = await family(`KPROOF-LR أسرة ب ${tag}`);
  const famC = await family(`KPROOF-LR أسرة ج ${tag}`);
  const memberA = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famA}' and "Relation" <> 1 order by "CreatedAtUtc" limit 1`)
    || sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famA}' order by "CreatedAtUtc" desc limit 1`);
  const headA = sql1(`select "Id" from ben."Beneficiaries" where "FamilyId"='${famA}' order by "CreatedAtUtc" limit 1`);

  const tokens = { admin, sk: await userToken(admin, sk), im: await userToken(admin, im) };
  log(`LR world ${tag}: w1 ${w1}, w2 ${w2}, A ${famA}, B ${famB}, C ${famC}`);
  const w = { tag, tokens, users: { sk, im }, ids: { w1, w2, d1, d2, wheelchair, crutch, bed, blanket, famA, famB, famC, memberA, headA, goods, piece } };
  return Object.assign(w, helpers(w));
}

function helpers(w) {
  const t = w.tokens;
  const h = {
    /** lines: [productId, quantity, unitValue?, serials?]. A Donation receipt stock entry (INV2); submitted unless told not
     *  to. Returns the entry id. */
    async receipt(warehouseId, supplierId, lines, { confirm = true, token = t.admin } = {}) {
      return (await api('POST', '/api/inventory/stock-entries', token, {
        header: h.header({ entryType: 'Receipt', purpose: 'Donation', targetWarehouseId: warehouseId, supplierId }),
        lines: lines.map(([productId, quantity, unitValue = 100, serialNumbers = null]) => ({ productId, quantity, unitValue, serialNumbers })),
        submit: confirm,
      })).id;
    },
    /** A stock entry header with every field null but the given ones (inv2.mjs `hdr`). */
    header: (fields) => ({
      entryType: null, purpose: null, postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, supplierId: null,
      familyId: null, beneficiaryId: null, kitchenId: null, kitchenRequestId: null, purchaseOrderId: null, sourceEntryId: null,
      stockSource: null, stockSourceSupplierId: null, reason: null, referenceNumber: `KPROOF-${w.tag}`, notes: 'KPROOF LR', ...fields,
    }),
    /** Creates a stock entry (submitted unless `submit: false`) and returns its id. */
    async entry(fields, lines, { submit = true, token = t.admin } = {}) {
      return (await api('POST', '/api/inventory/stock-entries', token, { header: h.header(fields), lines, submit })).id;
    },
    /** Discards a Draft stock entry (an unsubmitted draft is set inactive, never cancelled). */
    discard: (id) => api('DELETE', `/api/inventory/stock-entries/${id}`, t.admin, undefined, [204]),
    /** Cancels a submitted stock entry (its ledger rows are reversed). */
    cancel: (id, reason = 'KPROOF LR', expected = [204]) => api('POST', `/api/inventory/stock-entries/${id}/cancel`, t.admin, { reason }, expected),
    lendable: (productId, on = true, registerExisting = false, token = t.admin) =>
      api('PUT', `/api/inventory/products/${productId}/lendable`, token, { isLendable: on, defaultLoanDays: null, registerExisting }),
    units: async (productId, warehouseId = null) => (await api('GET',
      `/api/inventory/lendable-units?productId=${productId}${warehouseId ? `&warehouseId=${warehouseId}` : ''}`, t.admin)),
    stock: (productId, warehouseId) =>
      Number(sql1(`select coalesce(sum("Quantity"),0) from inv."Stock" where "ProductId"='${productId}' and "WarehouseId"='${warehouseId}'`)),
  };
  return h;
}

/** D7: every (product, warehouse, batch) of a lendable product - stock = units counted in stock. Returns the rows off. */
export function invariantD7() {
  return sql(`
    with s as (select st."ProductId", st."WarehouseId", st."BatchId", st."Quantity" from inv."Stock" st
               join inv."Products" p on p."Id"=st."ProductId" where p."IsLendable"),
         u as (select "ProductId", "WarehouseId", "BatchId", count(*) n from inv."LendableUnits"
               where "WarehouseId" is not null and "Status" in (1,3,4) group by 1,2,3)
    select coalesce(s."ProductId",u."ProductId"), coalesce(s."WarehouseId",u."WarehouseId"), coalesce(s."Quantity",0), coalesce(u.n,0)
    from s full join u on s."ProductId"=u."ProductId" and s."WarehouseId"=u."WarehouseId" and s."BatchId"=u."BatchId"
    where coalesce(s."Quantity",0) <> coalesce(u.n,0)
      and coalesce(s."ProductId",u."ProductId") in (select "Id" from inv."Products" where "IsLendable")`).trim();
}

/** ERD §3 replay (R5): each unit's latest event must give its current status, condition and warehouse; the chain of
 *  before → after must be continuous. Returns the rows off. */
export function replayMismatches() {
  return sql(`
    with e as (select ev.*, row_number() over (partition by "UnitId" order by "OccurredAtUtc", "Id") rn,
                      lag("StatusAfter") over (partition by "UnitId" order by "OccurredAtUtc", "Id") prev_status,
                      lag("ConditionAfter") over (partition by "UnitId" order by "OccurredAtUtc", "Id") prev_cond,
                      lag("WarehouseId") over (partition by "UnitId" order by "OccurredAtUtc", "Id") prev_wh
               from inv."LendableUnitEvents" ev),
         last as (select distinct on ("UnitId") * from e order by "UnitId", "OccurredAtUtc" desc, "Id" desc)
    select u."UnitNumber", 'final' from inv."LendableUnits" u join last l on l."UnitId"=u."Id"
      where l."StatusAfter" <> u."Status" or l."ConditionAfter" <> u."Condition" or l."WarehouseId" is distinct from u."WarehouseId"
    union all
    select u."UnitNumber", 'chain' from e join inv."LendableUnits" u on u."Id"=e."UnitId"
      where e.rn > 1 and (e."StatusBefore" is distinct from e.prev_status or e."ConditionBefore" is distinct from e.prev_cond
                          or e."WarehouseIdBefore" is distinct from e.prev_wh)
    union all
    select u."UnitNumber", 'no events' from inv."LendableUnits" u where not exists (select 1 from inv."LendableUnitEvents" x where x."UnitId"=u."Id")`).trim();
}
