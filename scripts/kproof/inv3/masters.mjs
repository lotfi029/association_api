// INV3 P2 proofs - items, variants, attributes, units and conversions (plan P2 proofs 1-6, plus the §5 cases of
// UomResolver and VariantGenerator through their endpoints - C5: no test project). Each step quotes what it checked.
import { api, sql1, eq, ok, suite, log } from '../proofs/lib.mjs';
import { attribute, conversion, expectError, freeCode, group, plainItem, unit } from './inv3lib.mjs';

export default async function masters(admin) {
  const s = suite('inv3-masters');
  const bag = await unit(admin, 'شيكارة', 'bag', false);
  const kg = await unit(admin, 'كيلو', 'kg', true);
  const g = await unit(admin, 'جرام', 'g', true);
  const piece = await unit(admin, 'قطعة', 'pc', false);
  const carton = await unit(admin, 'كرتونة', 'ctn', false);
  const food = await group(admin, 'مواد غذائية');
  const brand = await attribute(admin, 'الماركة', [['DOH', 'الدوحة'], ['DUH', 'الضحى']]);
  const pack = await attribute(admin, 'العبوة', [['1K', '1 كجم'], ['5K', '5 كجم']]);
  const riceCode = freeCode('RICE');
  let rice, variants = [];

  await s.proof('P2.1', 'template rice, Brand {DOH, DUH} × Pack {1K, 5K} → 4 variants with codes RICE-DOH-5K, …', async () => {
    rice = (await api('POST', '/api/inventory/items', admin, {
      code: riceCode, nameAr: 'أرز', itemGroupId: food, stockUomId: bag, isTemplate: true, attributeIds: [brand.id, pack.id], description: null,
    })).id;
    const ids = [brand.values.DOH, brand.values.DUH, pack.values['1K'], pack.values['5K']];
    const preview = await api('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: [...ids].reverse() });
    eq(preview.length, 4, 'preview rows');
    log(`  preview: ${preview.map((p) => `${p.code} «${p.nameAr}» exists=${p.exists}`).join(' | ')}`);
    eq(preview.map((p) => p.code).join(','), `${riceCode}-DOH-1K,${riceCode}-DOH-5K,${riceCode}-DUH-1K,${riceCode}-DUH-5K`, 'codes in attribute order');
    // §5: the key is stable whatever order the values were picked in
    const again = await api('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: ids });
    eq(again.map((p) => p.variantKey).join(','), preview.map((p) => p.variantKey).join(','), 'stable VariantKey');
    const created = await api('POST', `/api/inventory/items/${rice}/variants`, admin, { combos: preview.map((p) => p.valueIds) });
    variants = created.ids;
    eq(variants.length, 4, 'variants created');
    const rows = sql1(`select string_agg("Code" || '/' || ("VariantOfId" = '${rice}')::text || '/' || ("StockUomId" = '${bag}')::text, ',' order by "Code") from inv."Items" where "VariantOfId" = '${rice}'`);
    log(`  psql: ${rows}`);
    ok(!rows.includes('false'), 'every variant points at the template and has its stock unit');
    // §5: an existing combination is marked, not dropped
    const marked = await api('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: ids });
    eq(marked.filter((p) => p.exists).length, 4, 'all four now marked exists');
  });

  await s.proof('P2.2', 'generating the same combination again → 409 Variant.DuplicateCombination', async () => {
    await expectError('POST', `/api/inventory/items/${rice}/variants`, admin, { combos: [[brand.values.DOH, pack.values['5K']]] }, 409, 'Variant.DuplicateCombination');
  });

  await s.proof('P2.3', 'leaving out the Pack value → 400 Variant.MissingAttribute (create and preview)', async () => {
    await expectError('POST', `/api/inventory/items/${rice}/variants`, admin, { combos: [[brand.values.DOH]] }, 400, 'Variant.MissingAttribute');
    await expectError('POST', `/api/inventory/items/${rice}/variants/preview`, admin, { valueIds: [brand.values.DOH, brand.values.DUH] }, 400, 'Variant.MissingAttribute');
  });

  await s.proof('P2.4', 'a duplicate conversion pair in either direction → 409 UomConversion.Duplicate', async () => {
    await conversion(admin, kg, g, 1000);
    await expectError('POST', '/api/inventory/uom-conversions', admin, { fromUomId: kg, toUomId: g, factor: 1000 }, 409, 'UomConversion.Duplicate');
    await expectError('POST', '/api/inventory/uom-conversions', admin, { fromUomId: g, toUomId: kg, factor: 0.001 }, 409, 'UomConversion.Duplicate');
    await expectError('POST', '/api/inventory/uom-conversions', admin, { fromUomId: kg, toUomId: kg, factor: 1 }, 400);
  });

  await s.proof('P2.5', 'conversion test: 25 kg of 5 kg rice → 5 bag (item); sugar g → kg (reverse); rice g → Uom.NoConversion', async () => {
    const rice5 = sql1(`select "Id" from inv."Items" where "Code" = '${riceCode}-DOH-5K'`);
    await api('POST', `/api/inventory/items/${rice5}/uoms`, admin, { uomId: kg, factor: 0.2 }, [204]);
    const t1 = await api('GET', `/api/inventory/uom-conversions/test?itemId=${rice5}&uomId=${kg}&qty=25`, admin);
    log(`  rice 25 kg: factor ${t1.factor} source ${t1.source} stockQty ${t1.stockQty}`);
    eq(`${t1.stockQty}/${t1.source}`, '5/Item', '25 kg → 5 bag from the item conversion');
    const sugar = await plainItem(admin, 'سكر', food, kg, freeCode('SUGAR'));
    const t2 = await api('GET', `/api/inventory/uom-conversions/test?itemId=${sugar}&uomId=${g}&qty=2500`, admin);
    log(`  sugar 2500 g: factor ${t2.factor} source ${t2.source} stockQty ${t2.stockQty}`);
    eq(`${t2.factor}/${t2.source}/${t2.stockQty}`, '0.001/Reverse/2.5', 'g → kg through the reverse of kg → g');
    await expectError('GET', `/api/inventory/uom-conversions/test?itemId=${rice5}&uomId=${g}&qty=1`, admin, undefined, 400, 'Uom.NoConversion');
    // §5: the stock unit itself; global U→S; item wins over global
    const t3 = await api('GET', `/api/inventory/uom-conversions/test?itemId=${rice5}&uomId=${bag}&qty=3`, admin);
    eq(`${t3.factor}/${t3.source}`, '1/Stock', 'the stock unit');
    const oil = await plainItem(admin, 'زيت 1 لتر', food, piece, freeCode('OIL1L'));
    await conversion(admin, carton, piece, 10);
    const t4 = await api('GET', `/api/inventory/uom-conversions/test?itemId=${oil}&uomId=${carton}&qty=2`, admin);
    eq(`${t4.factor}/${t4.source}/${t4.stockQty}`, '10/Global/20', 'global Carton → Piece');
    await api('POST', `/api/inventory/items/${oil}/uoms`, admin, { uomId: carton, factor: 12 }, [204]);
    const t5 = await api('GET', `/api/inventory/uom-conversions/test?itemId=${oil}&uomId=${carton}&qty=10`, admin);
    eq(`${t5.factor}/${t5.source}/${t5.stockQty}`, '12/Item/120', 'the item conversion (Carton = 12) wins over the global one');
    const units = await api('GET', `/api/inventory/items/${oil}/uoms`, admin);
    log(`  oil units: ${units.map((u) => `${u.nameAr}×${u.factor}(${u.source})`).join(', ')}`);
    await expectError('POST', `/api/inventory/items/${oil}/uoms`, admin, { uomId: piece, factor: 1 }, 400, 'ItemUom.IsStockUnit');
  });

  await s.proof('P2.6', '\\d inv."Items" shows CK_Items_Kind and the partial unique index on (VariantOfId, VariantKey)', async () => {
    const ck = sql1(`select pg_get_constraintdef(oid) from pg_constraint where conname = 'CK_Items_Kind'`);
    const ux = sql1(`select indexdef from pg_indexes where schemaname = 'inv' and indexname = 'UX_Items_VariantKey'`);
    log(`  CK_Items_Kind: ${ck}`);
    log(`  UX_Items_VariantKey: ${ux}`);
    ok(ck.includes('IsTemplate') && ck.includes('VariantOfId'), 'the kind check');
    ok(ux.includes('UNIQUE') && ux.includes('WHERE ("VariantOfId" IS NOT NULL)'), 'the partial unique index');
    const pair = sql1(`select indexdef from pg_indexes where schemaname = 'inv' and indexname = 'UX_UomConversions_Pair'`);
    log(`  UX_UomConversions_Pair: ${pair}`);
    ok(pair.includes('LEAST') && pair.includes('GREATEST'), 'the pair index');
  });

  await s.proof('P2.7', 'lending flag (D15/D16): a template copies it to every variant; a variant refuses; a fractional stock unit refuses', async () => {
    const chairCode = freeCode('WCHAIR');
    const size = await attribute(admin, 'المقاس', [['AD', 'كبار'], ['CH', 'أطفال']]);
    const chair = (await api('POST', '/api/inventory/items', admin, {
      code: chairCode, nameAr: 'كرسي متحرك', itemGroupId: food, stockUomId: piece, isTemplate: true, attributeIds: [size.id], description: null,
    })).id;
    await api('POST', `/api/inventory/items/${chair}/variants`, admin, { combos: [[size.values.AD], [size.values.CH]] });
    await api('PUT', `/api/inventory/items/${chair}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, [204]);
    const flags = sql1(`select string_agg("IsLendable"::text || '/' || "DefaultLoanDays", ',') from inv."Items" where "VariantOfId" = '${chair}'`);
    log(`  variants after the template flag: ${flags}`);
    eq(flags, 'true/30,true/30', 'copied to both variants');
    const variant = sql1(`select "Id" from inv."Items" where "VariantOfId" = '${chair}' limit 1`);
    await expectError('PUT', `/api/inventory/items/${variant}/lendable`, admin, { isLendable: false, defaultLoanDays: null }, 400, 'Variant.LendableFromTemplate');
    const flour = await plainItem(admin, 'دقيق', food, kg, freeCode('FLOUR'));
    await expectError('PUT', `/api/inventory/items/${flour}/lendable`, admin, { isLendable: true, defaultLoanDays: 30 }, 400, 'Item.LendableNeedsWholeUnit');
    await expectError('PUT', `/api/inventory/items/${chair}/active`, admin, { isActive: false }, 409, 'Item.TemplateHasActiveVariants');
    await expectError('PUT', `/api/inventory/uoms/${piece}`, admin, { nameAr: 'قطعة', symbol: 'pc', allowsFractions: true }, 400, 'Item.LendableNeedsWholeUnit');
    await expectError('PUT', `/api/inventory/uoms/${bag}/active`, admin, { isActive: false }, 409, 'Uom.InUse');
    const filtered = await api('GET', `/api/inventory/items?lendable=true&kind=variant&templateId=${chair}`, admin);
    eq(filtered.length, 2, 'lendable + variant + template filters');
  });

  return s.results;
}
