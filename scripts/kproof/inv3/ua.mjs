// INV3-UA proofs - the unit attribute (U1-U12) and lendable on create (L1-L6), plus the owner review N2-N4.
//   node scripts/kproof/inv3/run.mjs ua
// Every request goes through the API; each step quotes the response or a psql read. Arabic is built here in node (H4).
import { api, sql1, eq, ok, suite, log } from '../proofs/lib.mjs';
import { expectError, group, tag, unit } from './inv3lib.mjs';

const today = () => sql1(`select (now() at time zone 'Africa/Cairo')::date`);
const line = (itemId, qty, extra = {}) => ({
  itemId, uomId: null, qty, rate: null, countedQty: null, returnAgainstLineId: null, purchaseOrderLineId: null,
  serialNumbers: null, autoNumber: false, unitIds: null, notes: null, ...extra,
});
const header = (h) => ({
  postingDate: today(), sourceWarehouseId: null, targetWarehouseId: null, receiptKind: null, supplierId: null, issueTo: null,
  familyId: null, beneficiaryId: null, purchaseOrderId: null, reason: null, referenceNumber: null, notes: 'KPROOF INV3-UA', ...h,
});
const itemBody = (b) => ({ code: null, description: null, attributeIds: null, isTemplate: false, ...b });

export default async function ua(admin) {
  const s = suite('inv3-ua');
  const t = tag();
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const kg = await unit(admin, 'كيلو', 'kg', true);
  const bag = await unit(admin, 'كيس', 'bag', false);
  const carton = await unit(admin, 'كرتونة', 'ctn', false);
  const food = await group(admin, 'مواد غذائية');
  const attrPath = '/api/inventory/item-attributes';
  let pack, brand, rice, variants = {};

  await s.proof('UA.1', 'migration: ItemAttributeValues.UomId + filtered unique index, ItemAttributes.IsUnit', async () => {
    const col = sql1(`select data_type || '/' || is_nullable from information_schema.columns where table_schema='inv' and table_name='ItemAttributeValues' and column_name='UomId'`);
    const idx = sql1(`select indexdef from pg_indexes where schemaname='inv' and indexname='UX_ItemAttributeValues_AttributeId_UomId'`);
    const isUnit = sql1(`select data_type || '/' || is_nullable || '/' || column_default from information_schema.columns where table_schema='inv' and table_name='ItemAttributes' and column_name='IsUnit'`);
    log(`  UomId ${col}; IsUnit ${isUnit}`);
    log(`  ${idx}`);
    eq(col, 'uuid/YES', 'UomId column');
    ok(idx.includes('WHERE ("UomId" IS NOT NULL)'), 'filtered unique index');
    eq(isUnit, 'boolean/NO/false', 'IsUnit default false');
  });

  await s.proof('UA.2', 'a unit attribute «KPROOF العبوة» with كيس / كرتونة, and a brand attribute with 2 values', async () => {
    pack = (await api('POST', attrPath, admin, { nameAr: `KPROOF العبوة ${t}`, isUnit: true })).id;
    const vBag = (await api('POST', `${attrPath}/${pack}/values`, admin, { value: 'كيس', code: 'BAG', sortOrder: 0, uomId: bag })).id;
    const vCtn = (await api('POST', `${attrPath}/${pack}/values`, admin, { value: 'كرتونة', code: 'CTN', sortOrder: 0, uomId: carton })).id;
    brand = (await api('POST', attrPath, admin, { nameAr: `KPROOF الماركة ${t}` })).id;
    const vDoha = (await api('POST', `${attrPath}/${brand}/values`, admin, { value: 'الدوحة', code: 'DOHA', sortOrder: 0 })).id;
    const vDuha = (await api('POST', `${attrPath}/${brand}/values`, admin, { value: 'الضحى', code: 'DUHA', sortOrder: 0 })).id;
    Object.assign(variants, { vBag, vCtn, vDoha, vDuha });
    const list = await api('GET', `${attrPath}?includeInactive=true`, admin);
    const a = list.find((x) => x.id === pack);
    log(`  GET: ${a.nameAr} isUnit=${a.isUnit}; values ${a.values.map((v) => `${v.value}→${v.uomNameAr}`).join(', ')}`);
    eq(a.isUnit, true, 'isUnit');
    eq(a.values.map((v) => v.uomNameAr).join(','), 'كيس,كرتونة', 'value units');
  });

  await s.proof('UA.3', 'template «أرز» (Brand + العبوة): preview 4 rows with their units; variants in two different units', async () => {
    rice = (await api('POST', '/api/inventory/items', admin, itemBody({
      code: `KPUA-RICE-${t}`, nameAr: `KPROOF أرز ${t}`, itemGroupId: food, stockUomId: bag, isTemplate: true, attributeIds: [brand, pack],
    }))).id;
    const ids = [variants.vDoha, variants.vDuha, variants.vBag, variants.vCtn];
    const preview = await api('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: ids });
    log(`  preview: ${preview.map((p) => `${p.code} → ${p.stockUomNameAr}`).join(' | ')}`);
    eq(preview.length, 4, 'rows');
    eq(preview.map((p) => p.stockUomNameAr).join(','), 'كيس,كرتونة,كيس,كرتونة', 'units per row');
    const created = await api('POST', `/api/inventory/items/${rice}/variants`, admin, { combos: preview.map((p) => p.valueIds) });
    eq(created.ids.length, 4, 'created');
    const rows = sql1(`select string_agg(i."Code" || '=' || u."NameAr", ', ' order by i."Code") from inv."Items" i join inv."UnitsOfMeasure" u on u."Id" = i."StockUomId" where i."VariantOfId" = '${rice}'`);
    log(`  psql SELECT "Code","StockUomId" … WHERE "VariantOfId" = rice: ${rows}`);
    eq(sql1(`select count(distinct "StockUomId") from inv."Items" where "VariantOfId" = '${rice}'`), '2', 'two different units');
    variants.items = Object.fromEntries((sql1(`select string_agg("Code" || ':' || "Id", ',') from inv."Items" where "VariantOfId" = '${rice}'`)).split(',').map((x) => x.split(':')));
  });

  const code = (suffix) => `KPUA-RICE-${t}-${suffix}`;
  const wh = (await api('POST', '/api/inventory/warehouses', admin, { nameAr: `KPROOF مخزن الوحدات ${t}`, warehouseType: 'Main', categoryId: '0193a000-0000-7000-8000-00000000c001', address: null, notes: 'KPROOF INV3-UA' })).id;

  await s.proof('UA.3b', 'N2: a receipt per variant in its own unit; ledger in each unit; balance and levels per unit; كيس on the carton variant → Uom.NoConversion', async () => {
    const dohaBag = variants.items[code('DOHA-BAG')], dohaCtn = variants.items[code('DOHA-CTN')];
    const pr = await api('POST', '/api/inventory/opening-balances', admin, { header: header({ targetWarehouseId: wh }), lines: [
      line(dohaBag, 10, { rate: 50 }), line(dohaCtn, 3, { rate: 400 }),
    ] });
    await api('POST', `/api/inventory/opening-balances/${pr.id}/submit`, admin, {});
    const ledger = sql1(`select string_agg(i."Code" || ' ' || e."ActualQty"::numeric(18,3) || ' ' || u."NameAr", ' | ' order by i."Code") from inv."StockLedgerEntries" e join inv."Items" i on i."Id" = e."ItemId" join inv."UnitsOfMeasure" u on u."Id" = i."StockUomId" where e."VoucherId" = '${pr.id}'`);
    log(`  psql ledger: ${ledger}`);
    ok(ledger.includes('10.000 كيس') && ledger.includes('3.000 كرتونة'), 'each variant in its own unit');
    const bal = await api('GET', `/api/inventory/reports/stock-balance?groupBy=template&itemIds=${rice}`, admin);
    log(`  stock-balance groupBy=template: ${bal.rows.map((r) => `${r.nameAr} ${r.qty} ${r.stockUomNameAr}`).join(' | ')}`);
    eq(bal.rows.length, 2, 'two lines, no total across units');
    const byWh = await api('GET', `/api/inventory/reports/stock-balance?groupBy=warehouse&itemIds=${rice}&warehouseId=${wh}`, admin);
    log(`  stock-balance groupBy=warehouse (item page): ${byWh.rows.map((r) => `${r.qty} ${r.stockUomNameAr}`).join(' | ')}`);
    eq(byWh.rows.length, 2, 'per unit on the item page');
    const levels = (await api('GET', `/api/inventory/items/${rice}/stock-levels`, admin)).filter((l) => l.warehouseId === wh);
    log(`  stock-levels: ${levels.map((l) => `${l.onHand} ${l.uomNameAr}`).join(' | ')}`);
    eq(levels.length, 2, 'per unit levels');
    const r = await api('POST', '/api/inventory/opening-balances', admin, { header: header({ targetWarehouseId: wh }), lines: [line(dohaCtn, 2, { uomId: bag, rate: 40 })] }, [200, 201, 400]);
    if (r?.title) {
      log(`  carton variant in كيس at create -> ${r.title} «${r.detail}»`);
      eq(r.title, 'Uom.NoConversion', 'no conversion');
    } else {
      await expectError('POST', `/api/inventory/opening-balances/${r.id}/submit`, admin, {}, 400, 'Uom.NoConversion');
    }
  });

  await s.proof('UA.4', 'U7: the template unit change leaves the variants; N3: a lendable unit template refuses a fractional unit', async () => {
    const before = sql1(`select string_agg("StockUomId"::text, ',' order by "Code") from inv."Items" where "VariantOfId" = '${rice}'`);
    await api('PUT', `/api/inventory/items/${rice}`, admin, { nameAr: `KPROOF أرز ${t}`, itemGroupId: food, stockUomId: piece, description: null });
    const after = sql1(`select string_agg("StockUomId"::text, ',' order by "Code") from inv."Items" where "VariantOfId" = '${rice}'`);
    log(`  template unit → قطعة; template now ${sql1(`select u."NameAr" from inv."Items" i join inv."UnitsOfMeasure" u on u."Id"=i."StockUomId" where i."Id"='${rice}'`)}; variants unchanged: ${before === after}`);
    eq(after, before, 'variants keep their units');
    const lt = (await api('POST', '/api/inventory/items', admin, itemBody({
      code: `KPUA-LT-${t}`, nameAr: `KPROOF جهاز ${t}`, itemGroupId: food, stockUomId: piece, isTemplate: true, attributeIds: [pack],
      isLendable: true, defaultLoanDays: 30,
    }))).id;
    await expectError('PUT', `/api/inventory/items/${lt}`, admin, { nameAr: `KPROOF جهاز ${t}`, itemGroupId: food, stockUomId: kg, description: null }, 400, 'Item.LendableNeedsWholeUnit');
  });

  await s.proof('UA.5', 'the six new codes, once each', async () => {
    await expectError('PUT', `${attrPath}/${pack}`, admin, { nameAr: `KPROOF العبوة ${t}`, isActive: true, isUnit: false }, 409, 'ItemAttribute.KindLocked');
    await expectError('POST', `${attrPath}/${pack}/values`, admin, { value: 'شوال', code: 'SACK', sortOrder: 0 }, 400, 'AttributeValue.UomRequired');
    await expectError('POST', `${attrPath}/${brand}/values`, admin, { value: 'المراعي', code: 'MAR', sortOrder: 0, uomId: bag }, 400, 'AttributeValue.UomNotAllowed');
    await expectError('POST', `${attrPath}/${pack}/values`, admin, { value: 'كيس كبير', code: 'BBAG', sortOrder: 0, uomId: bag }, 409, 'AttributeValue.UomDuplicate');
    await expectError('PUT', `${attrPath}/${pack}/values/${variants.vBag}`, admin, { value: 'كيس', code: 'BAG', sortOrder: 0, isActive: true, uomId: piece }, 409, 'AttributeValue.UomLocked');
    const pack2 = (await api('POST', attrPath, admin, { nameAr: `KPROOF الحجم ${t}`, isUnit: true })).id;
    await expectError('POST', '/api/inventory/items', admin, itemBody({ nameAr: `KPROOF مكرر ${t}`, itemGroupId: food, stockUomId: bag, isTemplate: true, attributeIds: [pack, pack2] }), 400, 'Item.UnitAttributeDuplicate');
  });

  await s.proof('UA.N4', 'N4: a unit value whose unit was deactivated → Item.UomNotFound on preview and create', async () => {
    const odd = await unit(admin, `KPROOF وحدة مؤقتة ${t}`, `tmp${t}`.slice(0, 10), false);
    const vOdd = (await api('POST', `${attrPath}/${pack}/values`, admin, { value: `مؤقت ${t}`, code: `TMP${t}`.slice(0, 20), sortOrder: 0, uomId: odd })).id;
    await api('PUT', `/api/inventory/uoms/${odd}/active`, admin, { isActive: false });
    try {
      await expectError('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: [variants.vDoha, vOdd] }, 400, 'Item.UomNotFound');
      await expectError('POST', `/api/inventory/items/${rice}/variants`, admin, { combos: [[variants.vDoha, vOdd]] }, 400, 'Item.UomNotFound');
    } finally {
      await api('PUT', `/api/inventory/uoms/${odd}/active`, admin, { isActive: true });
    }
  });

  await s.proof('UA.6', 'L1/L5: POST /items isLendable:true, defaultLoanDays:14 → one row, lendable', async () => {
    const id = (await api('POST', '/api/inventory/items', admin, itemBody({ nameAr: `KPROOF كرسي متحرك ${t}`, itemGroupId: food, stockUomId: piece, isLendable: true, defaultLoanDays: 14 }))).id;
    const row = sql1(`select "IsLendable" || '/' || "DefaultLoanDays" from inv."Items" where "Id" = '${id}'`);
    log(`  psql IsLendable/DefaultLoanDays: ${row}`);
    eq(row, 'true/14', 'lendable row');
  });

  await s.proof('UA.7', 'L3: lendable with a fractional stock unit → Item.LendableNeedsWholeUnit, no row', async () => {
    const name = `KPROOF سكر إعارة ${t}`;
    await expectError('POST', '/api/inventory/items', admin, itemBody({ nameAr: name, itemGroupId: food, stockUomId: kg, isLendable: true, defaultLoanDays: 14 }), 400, 'Item.LendableNeedsWholeUnit');
    eq(sql1(`select count(*) from inv."Items" where "NameAr" = '${name}'`), '0', 'no row');
  });

  await s.proof('UA.8', 'L4: lendable template + a fractional unit value → variants refused, 0 rows; turning lending on refused', async () => {
    const weight = (await api('POST', attrPath, admin, { nameAr: `KPROOF الوزن ${t}`, isUnit: true })).id;
    const vKg = (await api('POST', `${attrPath}/${weight}/values`, admin, { value: 'كيلو', code: 'KG', sortOrder: 0, uomId: kg })).id;
    const vPc = (await api('POST', `${attrPath}/${weight}/values`, admin, { value: 'قطعة', code: 'PC', sortOrder: 0, uomId: piece })).id;
    const lt = (await api('POST', '/api/inventory/items', admin, itemBody({
      code: `KPUA-LW-${t}`, nameAr: `KPROOF عكاز ${t}`, itemGroupId: food, stockUomId: piece, isTemplate: true, attributeIds: [weight], isLendable: true, defaultLoanDays: 30,
    }))).id;
    const count = () => sql1(`select count(*) from inv."Items" where "VariantOfId" = '${lt}'`);
    log(`  variants before: ${count()}`);
    await expectError('POST', `/api/inventory/items/${lt}/variants`, admin, { combos: [[vPc], [vKg]] }, 400, 'Item.LendableNeedsWholeUnit');
    log(`  variants after: ${count()}`);
    eq(count(), '0', 'nothing written');
    const plain = (await api('POST', '/api/inventory/items', admin, itemBody({
      code: `KPUA-NL-${t}`, nameAr: `KPROOF غير معار ${t}`, itemGroupId: food, stockUomId: piece, isTemplate: true, attributeIds: [weight],
    }))).id;
    await api('POST', `/api/inventory/items/${plain}/variants`, admin, { combos: [[vPc], [vKg]] });
    await expectError('PUT', `/api/inventory/items/${plain}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, 400, 'Item.LendableNeedsWholeUnit');
  });

  await s.proof('UA.9', 'U11: the stock ledger opening quantity of a mixed-unit template is null (value kept)', async () => {
    const tomorrow = sql1(`select ((now() at time zone 'Africa/Cairo')::date + 1)::text`);
    const led = await api('GET', `/api/inventory/reports/stock-ledger?templateId=${rice}&from=${tomorrow}`, admin);
    log(`  opening qty ${led.openingQty}, value ${led.openingValue}`);
    eq(led.openingQty, null, 'no quantity across units');
    ok(Number(led.openingValue) > 0, 'value kept');
  });

  return s.results;
}
