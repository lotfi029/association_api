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
