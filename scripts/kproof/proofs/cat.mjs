// CAT (category tree, up to 5 levels; the sub-category switch on category filters). PROGRESS ## CAT.
//   1  a 5-level chain is created; the list carries level and pathAr; a 6th level is refused (Category.TooDeep)
//   2  a category can't move under its own sub-category (Category.Cycle) nor become its own parent
//   3  a move that would push a subtree past 5 levels is refused; a legal move works and a rename never fails
//   4  deactivate is refused with active sub-categories; activate and create are refused under an inactive parent
//   5  products: categoryId takes sub-categories by default, includeSubcategories=false is the exact category
//   6  the reports accept the switch: current stock, low stock, aid value, supplier catalogue
// Every write is KPROOF data in the run's own fixture (BR-007: nothing is deleted).
import { api, eq, ok, request, suite } from './lib.mjs';

export default async function cat(f) {
  const s = suite('cat');
  const A = f.tokens.admin;
  const base = '/api/inventory/categories';
  const name = (n) => `KPROOF-تصنيف ${n} ${f.tag}`;
  const create = async (n, parentCategoryId = null) => (await api('POST', base, A, { nameAr: name(n), parentCategoryId })).id;
  const refused = async (method, path, body, status, code) => {
    const r = await request(method, path, { token: A, body });
    eq(r.status, status, `${method} ${path} status`);
    eq(r.data?.title, code, `${method} ${path} code`);
    ok(/[؀-ۿ]/.test(r.data?.detail ?? ''), `${code} has an Arabic detail (got: ${r.data?.detail})`);
    return r.data;
  };
  const list = async () => api('GET', `${base}?includeInactive=true`, A);
  const chain = [];

  await s.proof('1', 'a 5-level chain; level and pathAr on the list; a 6th level is refused', async () => {
    let parent = null;
    for (let i = 1; i <= 5; i++) { parent = await create(`م${i}`, parent); chain.push(parent); }
    const rows = await list();
    chain.forEach((id, i) => {
      const row = rows.find((c) => c.id === id);
      eq(row.level, i + 1, `level of م${i + 1}`);
      eq(row.pathAr, chain.slice(0, i + 1).map((_, k) => name(`م${k + 1}`)).join(' / '), `path of م${i + 1}`);
      eq(row.parentCategoryId, i === 0 ? null : chain[i - 1], `parent of م${i + 1}`);
    });
    const d = await refused('POST', base, { nameAr: name('م6'), parentCategoryId: chain[4] }, 400, 'Category.TooDeep');
    ok(d.detail.includes('5'), `the limit is in the message (got: ${d.detail})`);
  });

  await s.proof('2', 'no cycle: not under its own sub-category, not its own parent', async () => {
    await refused('PUT', `${base}/${chain[0]}`, { nameAr: name('م1'), parentCategoryId: chain[2] }, 400, 'Category.Cycle');
    await refused('PUT', `${base}/${chain[1]}`, { nameAr: name('م2'), parentCategoryId: chain[1] }, 400, 'Category.CannotBeOwnParent');
    eq((await list()).find((c) => c.id === chain[0]).parentCategoryId, null, 'root unchanged');
  });

  let other;
  await s.proof('3', 'a move past 5 levels is refused; a legal move works; a rename keeps the parent', async () => {
    other = await create('آخر');
    const sub = await create('آخر-فرعي', other); // other (1) -> sub (2): height 2
    // under level 4 it would end at level 6
    await refused('PUT', `${base}/${other}`, { nameAr: name('آخر'), parentCategoryId: chain[3] }, 400, 'Category.TooDeep');
    // under level 3: levels 4 and 5 - allowed
    await api('PUT', `${base}/${other}`, A, { nameAr: name('آخر'), parentCategoryId: chain[2] }, [204]);
    let rows = await list();
    eq(rows.find((c) => c.id === other).level, 4, 'moved category level');
    eq(rows.find((c) => c.id === sub).level, 5, 'its sub-category follows');
    // back to the top, then a rename with the same parent on a level-5 category
    await api('PUT', `${base}/${other}`, A, { nameAr: name('آخر'), parentCategoryId: null }, [204]);
    await api('PUT', `${base}/${chain[4]}`, A, { nameAr: name('م5 معدّل'), parentCategoryId: chain[3] }, [204]);
    rows = await list();
    eq(rows.find((c) => c.id === other).level, 1, 'back at the top');
    ok(rows.find((c) => c.id === chain[4]).pathAr.endsWith(name('م5 معدّل')), 'renamed leaf path');
  });

  await s.proof('4', 'active rules: no deactivate over active children; nothing active under an inactive parent', async () => {
    await refused('PUT', `${base}/${chain[3]}/active`, { isActive: false }, 409, 'Category.HasActiveChildren');
    await api('PUT', `${base}/${chain[4]}/active`, A, { isActive: false }, [204]);
    await api('PUT', `${base}/${chain[3]}/active`, A, { isActive: false }, [204]);
    await refused('PUT', `${base}/${chain[4]}/active`, { isActive: true }, 409, 'Category.ParentInactive');
    await refused('POST', base, { nameAr: name('تحت موقوف'), parentCategoryId: chain[3] }, 409, 'Category.ParentInactive');
    await api('PUT', `${base}/${chain[3]}/active`, A, { isActive: true }, [204]);
    await api('PUT', `${base}/${chain[4]}/active`, A, { isActive: true }, [204]);
  });

  let pRoot; let pLeaf;
  await s.proof('5', 'products: sub-categories by default, the exact category with includeSubcategories=false', async () => {
    const product = async (n, categoryId) => (await api('POST', '/api/inventory/products', A, {
      sku: null, nameAr: `KPROOF-صنف تصنيف ${n} ${f.tag}`, categoryId, unitOfMeasureId: f.ids.unit, isBatchTracked: false, shelfLifeDays: null, description: null,
    })).id;
    pRoot = await product('جذر', chain[0]);
    pLeaf = await product('ورقة', chain[4]);
    const ids = async (q) => (await api('GET', `/api/inventory/products?categoryId=${chain[0]}${q}`, A)).map((p) => p.id).sort();
    eq(JSON.stringify(await ids('')), JSON.stringify([pRoot, pLeaf].sort()), 'default: the subtree');
    eq(JSON.stringify(await ids('&includeSubcategories=true')), JSON.stringify([pRoot, pLeaf].sort()), 'true: the subtree');
    eq(JSON.stringify(await ids('&includeSubcategories=false')), JSON.stringify([pRoot]), 'false: the exact category');
    const mid = (await api('GET', `/api/inventory/products?categoryId=${chain[2]}`, A)).map((p) => p.id);
    eq(JSON.stringify(mid), JSON.stringify([pLeaf]), 'a middle level reaches the leaf product');
  });

  await s.proof('6', 'reports accept the switch and narrow with it', async () => {
    await f.receipt(f.ids.main, [[pRoot, 3, 2], [pLeaf, 4, 2]]);
    const stock = async (q) => (await api('GET', `/api/inventory/reports/current-stock?categoryId=${chain[0]}&warehouseId=${f.ids.main}&pageSize=200${q}`, A));
    const all = await stock('');
    const exact = await stock('&includeSubcategories=false');
    eq(JSON.stringify(all.items.map((r) => r.productId).sort()), JSON.stringify([pRoot, pLeaf].sort()), 'current stock: the subtree');
    eq(JSON.stringify(exact.items.map((r) => r.productId)), JSON.stringify([pRoot]), 'current stock: the exact category');
    eq(all.totalCount, 2, 'current stock total (subtree)');
    eq(exact.totalCount, 1, 'current stock total (exact)');
    for (const path of ['low-stock', 'aid-value', 'supplier-catalogue']) {
      for (const q of ['', '&includeSubcategories=false']) {
        await api('GET', `/api/inventory/reports/${path}?categoryId=${chain[0]}${q}`, A, undefined, [200]);
      }
    }
  });

  return s.results;
}
