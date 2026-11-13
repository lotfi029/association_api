// INV3: shared helpers for the Inventory V3 proofs (scripts/kproof/inv3/run.mjs). Independent of the pre-V3 kproof
// fixture (proofs/lib.mjs fixture()), which builds pre-V3 inventory data. Arabic payloads are built here in node - never
// typed into a shell (H4). Every master is find-or-create by name, so a proof can be run again on the same database.
import { api, sql1, adminToken, fail } from '../proofs/lib.mjs';
export { api, sql1, adminToken, fail };
export { expectError } from '../proofs/finlib.mjs';

export const tag = () => Date.now().toString(36).toUpperCase();

/** Finds an active unit by name or creates it. */
export async function unit(admin, nameAr, symbol, allowsFractions) {
  const id = sql1(`select "Id" from inv."UnitsOfMeasure" where "NameAr" = '${nameAr}' order by "CreatedAtUtc" limit 1`);
  if (id) return id;
  return (await api('POST', '/api/inventory/uoms', admin, { nameAr, symbol, allowsFractions })).id;
}

export async function group(admin, nameAr) {
  const id = sql1(`select "Id" from inv."ItemGroups" where "NameAr" = '${nameAr}' order by "CreatedAtUtc" limit 1`);
  if (id) return id;
  return (await api('POST', '/api/inventory/item-groups', admin, { nameAr, parentId: null })).id;
}

export async function attribute(admin, nameAr, values) {
  let id = sql1(`select "Id" from inv."ItemAttributes" where "NameAr" = '${nameAr}' limit 1`);
  if (!id) id = (await api('POST', '/api/inventory/item-attributes', admin, { nameAr })).id;
  const out = { id, values: {} };
  let order = 1;
  for (const [code, value] of values) {
    let v = sql1(`select "Id" from inv."ItemAttributeValues" where "AttributeId" = '${id}' and "Code" = '${code}'`);
    if (!v) v = (await api('POST', `/api/inventory/item-attributes/${id}/values`, admin, { value, code, sortOrder: order })).id;
    out.values[code] = v;
    order++;
  }
  return out;
}

/** A free item code: `base` when unused, else base + a run tag. */
export function freeCode(base) {
  return sql1(`select count(*) from inv."Items" where "Code" = '${base}'`) === '0' ? base : `${base}${tag()}`;
}

export async function conversion(admin, fromUomId, toUomId, factor) {
  const id = sql1(`select "Id" from inv."UomConversions" where "IsActive" and (("FromUomId"='${fromUomId}' and "ToUomId"='${toUomId}') or ("FromUomId"='${toUomId}' and "ToUomId"='${fromUomId}'))`);
  if (id) return id;
  return (await api('POST', '/api/inventory/uom-conversions', admin, { fromUomId, toUomId, factor })).id;
}

export async function plainItem(admin, nameAr, groupId, stockUomId, code = null) {
  return (await api('POST', '/api/inventory/items', admin, { code, nameAr, itemGroupId: groupId, stockUomId, isTemplate: false, attributeIds: null, description: null })).id;
}

// ---- parties: reuse what the database has, else create (a fresh database has none) ----
import { familyHead } from '../proofs/lib.mjs';

/** An active supplier of these types (1 = Vendor; 2, 3 = donors), else a new KPROOF one. */
export async function supplier(admin, vendor) {
  const id = sql1(`select "Id" from sup."Suppliers" where "IsActive" and "SupplierType" in (${vendor ? '1' : '2,3'}) order by "CreatedAtUtc" limit 1`);
  if (id) return id;
  return (await api('POST', '/api/suppliers', admin, {
    nameAr: vendor ? 'KPROOF مورد INV3' : 'KPROOF متبرع INV3', supplierType: vendor ? 'Vendor' : 'DonorIndividual',
    phone: null, email: null, address: null, contactPerson: null, taxNumber: null, notes: null,
  })).id;
}

/** At least `n` active families (Status Active), creating KPROOF ones as needed; returns their ids, oldest first. */
export async function families(admin, n) {
  const have = () => (sql1(`select string_agg("Id"::text, ',' order by "CreatedAtUtc") from (select "Id", "CreatedAtUtc" from ben."Families" where "IsActive" and "Status" = 1 order by "CreatedAtUtc" limit ${n}) f`) || '').split(',').filter(Boolean);
  let ids = have();
  if (ids.length >= n) return ids;
  let social = sql1('select "Id" from ben."SocialStatuses" where "IsActive" order by "CreatedAtUtc" limit 1');
  if (!social) social = (await api('POST', '/api/social-statuses', admin, { nameAr: 'KPROOF حالة INV3' })).id;
  let caseType = sql1('select "Id" from ben."CaseTypes" where "IsActive" order by "CreatedAtUtc" limit 1');
  if (!caseType) caseType = (await api('POST', '/api/case-types', admin, { nameAr: 'KPROOF نوع INV3' }, [200, 201])).id;
  for (let i = ids.length; i < n; i++) {
    const name = `KPROOF أسرة INV3 ${tag()}-${i}`;
    // the legacy alias (no governorate required) - the shape lib.mjs's fixture uses
    await api('POST', '/api/beneficiaries', admin, { fullNameAr: name, socialStatusId: social, caseTypeIds: [caseType], head: familyHead(name) }, [200, 201]);
  }
  ids = have();
  return ids;
}
