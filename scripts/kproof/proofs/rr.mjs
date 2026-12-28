// RR (2026-12, association_docs modules/hr/roles-redesign/): the 15 default roles, each one job, defined in one table
// (Hr.Infrastructure/Access/RoleCatalog.cs). Proofs:
//   0  Seed.RolesRedesignV1 is written; every default role on the database holds exactly its RoleCatalog permissions, with the
//      catalog's Arabic name and description (a role an admin renamed or deleted is named in the marker and skipped here)
//   1  GET /api/roles, /api/roles/{id} and /api/employees/{id}/roles carry area, isDefault and matchesDefault
//   2  each role's own user: 200 on that job's screens, 403 on another job's
//   3  the three module settings permissions gate their routes, and only theirs; Settings.Update alone opens none of them
//   4  restore-defaults puts a changed role back; 404 for a role that is not a default one; 403 without AssignPermissions;
//      Admin keeps AssignPermissions
//   5  HR reads the roles and gives HR, Manager and Employee only (RR-D4)
//   6  the Auditor holds no permission that changes data, and no health, attachment or family export permission (RR-D3)
//   7  the role reads count members and permissions, the implied ones included; a member carries the department, and mayOpen says
//      whether the reader may open the person (association_docs#183)
// One user per role (kproof.rr.<role>@local) is made once and kept, so a run costs one login each (10 a minute per address).
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { api, eq, EXPECTED_CATALOG, EXPECTED_ROLE_CLAIMS, fail, log, ok, REPO, request, roleUser, sql, sql1, suite, tempPassword, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, freshNationalId, roleId } from './rvlib.mjs';

/** RoleCatalog.cs as { name: { nameAr, description, area, permissions } }; Admin's list is null (the whole registry). */
function readCatalog() {
  const source = readFileSync(join(REPO, 'src/Modules/Hr/Hr.Infrastructure/Access/RoleCatalog.cs'), 'utf8');
  const roles = {};
  for (const m of source.matchAll(/new\(\w+\.(\w+), "([^"]+)", "([^"]+)", RoleAreas\.(\w+), IsSystem: \w+,\s*\[([^\]]*)\]\)/g)) {
    roles[m[1]] = { nameAr: m[2], description: m[3], area: m[4], permissions: m[1] === 'Admin' ? null : [...m[5].matchAll(/"([^"]+)"/g)].map((p) => p[1]) };
  }
  return roles;
}

const SCREENS = {
  hr: '/api/employees', roles: '/api/roles', permissionNames: '/api/permissions/catalog', audit: '/api/audit', families: '/api/families', familyLists: '/api/case-types', sponsorships: '/api/spn/sponsorships',
  sponsorSettings: '/api/spn/settings', suppliers: '/api/suppliers', warehouses: '/api/inventory/warehouses', items: '/api/inventory/items',
  purchaseOrders: '/api/inventory/purchase-orders', inventorySettings: '/api/inventory/settings', stockBoard: '/api/inventory/dashboard',
  transactions: '/api/finance/transactions', funds: '/api/finance/funds', loans: '/api/finance/loans', financeSettings: '/api/finance/settings',
  meals: '/api/kitchen/meals', lines: '/api/kitchen/production-lines', kitchenSettings: '/api/kitchen/settings', password: '/api/settings/password-policy',
};

/** What each role's job opens. Everything else in SCREENS must answer 403. */
const OPENS = {
  Admin: Object.keys(SCREENS),
  HR: ['hr', 'roles', 'permissionNames'],
  Manager: ['hr'],
  Employee: [],
  Auditor: ['hr', 'roles', 'permissionNames', 'audit', 'families', 'sponsorships', 'sponsorSettings', 'suppliers', 'warehouses', 'items', 'purchaseOrders', 'stockBoard', 'transactions', 'funds', 'loans', 'meals', 'lines', 'kitchenSettings', 'password'],
  BeneficiaryOfficer: ['families', 'sponsorships', 'sponsorSettings'],
  BeneficiariesManager: ['families', 'familyLists', 'sponsorships', 'sponsorSettings'],
  SponsorshipOfficer: ['families', 'sponsorships', 'sponsorSettings', 'suppliers'],
  Storekeeper: ['families', 'suppliers', 'warehouses', 'items', 'purchaseOrders'],
  InventoryManager: ['families', 'suppliers', 'warehouses', 'items', 'purchaseOrders', 'inventorySettings', 'stockBoard'],
  Accountant: ['sponsorships', 'sponsorSettings', 'transactions', 'funds', 'loans'],
  LoansOfficer: ['loans'],
  FinanceManager: ['sponsorships', 'sponsorSettings', 'transactions', 'funds', 'loans', 'financeSettings'],
  KitchenManager: ['meals', 'lines', 'kitchenSettings', 'purchaseOrders'],
  // The kitchen reads its own purchase orders (Purchases.Receive / MaterialRequests.Submit open the route).
  Cook: ['meals', 'lines', 'kitchenSettings', 'purchaseOrders'],
};

const ID = '00000000-0000-7000-8000-000000000001';
const LISTS = ['social-statuses', 'case-types', 'beneficiary-priorities', 'governorates', 'centers', 'villages', 'income-types', 'expense-types',
  'document-types', 'education-statuses', 'work-statuses', 'health-statuses', 'income-statuses'];
const MODULE_ROUTES = {
  'Beneficiaries.Settings.Manage': [
    ...LISTS.flatMap((l) => [['GET', `/api/${l}`], ['POST', `/api/${l}`], ['PUT', `/api/${l}/${ID}`]]),
    ['GET', '/api/need-categories/tree'], ['POST', '/api/need-categories'], ['PUT', `/api/need-categories/${ID}`], ['POST', `/api/need-categories/${ID}/active`]],
  'Inventory.Settings.Manage': [['GET', '/api/inventory/settings'], ['PUT', '/api/inventory/settings/KPROOF.None']],
  'Finance.Settings.Manage': [['GET', '/api/finance/settings'], ['PUT', '/api/finance/settings/KPROOF.None']],
};

/** The lasting user `kproof.rr.<label>@local` holding exactly `roleName`; its password is the one every kproof user has. */
async function lastingUser(admin, label, roleName) {
  const email = `kproof.rr.${label}@local`.toLowerCase();
  const find = () => sql1(`select "Id" || ' ' || "UserName" from hr."AspNetUsers" where "Email" = '${email}'`);
  if (!find()) {
    const department = (await api('GET', '/api/departments', admin)).find((d) => d.isActive);
    const id = (await api('POST', '/api/employees', admin, {
      firstNameAr: 'KPROOF', lastNameAr: 'تجربة الأدوار', nationalId: freshNationalId(), departmentId: department.id, hireDate: '2026-01-01',
      notes: 'KPROOF RR', email, phoneNumber: null, dateOfBirth: null, address: null,
    }, [201])).id;
    await api('POST', `/api/employees/${id}/access/grant`, admin, { initialPassword: tempPassword() });
    // The other kproof users' password, copied as a hash: a forced change per user would cost three more logins each.
    sql(`update hr."AspNetUsers" set "MustChangePassword" = false, "PasswordHash" = (select "PasswordHash" from hr."AspNetUsers" where "Id" = '${roleUser('Cook').id}') where "Id" = '${id}'`);
  }
  const [id, userName] = find().split(' ');
  const held = await api('GET', `/api/employees/${id}/roles`, admin);
  for (const r of held.filter((x) => x.name !== roleName)) await api('DELETE', `/api/employees/${id}/roles/${r.id}`, admin);
  if (!held.some((r) => r.name === roleName)) await api('POST', `/api/employees/${id}/roles/${await roleId(admin, roleName)}`, admin);
  return { id, userName };
}

/** A lasting role of the proof's own, holding exactly `permissions`. */
async function lastingRole(admin, name, permissions) {
  const existing = (await api('GET', '/api/roles', admin)).find((r) => r.name === name);
  const id = existing?.id ?? (await api('POST', '/api/roles', admin, { name, nameAr: `KPROOF-دور تجربة ${name}`, description: 'KPROOF RR' }, [201])).id;
  await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions });
  return id;
}

export default async function rr(f) {
  const s = suite('rr');
  const { admin } = f.tokens;
  const catalog = readCatalog();
  const names = Object.keys(catalog);
  const roles = await api('GET', '/api/roles', admin);
  const byName = Object.fromEntries(roles.map((r) => [r.name, r]));
  const marker = sql1(`select "Description" from hr.settings where "Key" = 'Seed.RolesRedesignV1'`);
  const present = names.filter((n) => byName[n]);
  const tokens = {};

  await s.proof(0, 'The marker is written; every default role on the database = RoleCatalog (permissions, Arabic name, description)', async () => {
    ok(marker, 'Seed.RolesRedesignV1 is written');
    log(`rr 0: ${marker}`);
    eq(names.length, 15, 'roles in RoleCatalog');
    eq(names.sort().join(), Object.keys(EXPECTED_ROLE_CLAIMS).sort().join(), 'the roles lib.mjs pins');
    const all = (await api('GET', '/api/permissions/catalog', admin)).map((p) => p.permission);
    eq(all.length, EXPECTED_CATALOG, 'catalog');
    for (const name of names) {
      if (!byName[name]) { ok(marker.includes(name), `${name} is missing and the marker does not name it`); log(`rr 0: ${name} skipped by the step`); continue; }
      const want = (catalog[name].permissions ?? all).toSorted();
      const got = sql(`select c."ClaimValue" from hr."AspNetRoleClaims" c join hr."AspNetRoles" r on r."Id" = c."RoleId" where r."Name" = '${name}' and c."ClaimType" = 'permissions'`)
        .split(/\r?\n/).filter(Boolean).toSorted();
      eq(got.join(), want.join(), `${name}: role claims`);
      eq(got.length, EXPECTED_ROLE_CLAIMS[name], `${name}: count`);
      eq(byName[name].nameAr, catalog[name].nameAr, `${name}: Arabic name`);
      eq(byName[name].description, catalog[name].description, `${name}: description`);
    }
  });

  await s.proof(1, 'The role reads carry area, isDefault and matchesDefault', async () => {
    for (const r of roles) {
      const d = catalog[r.name];
      eq(r.isDefault, !!d, `${r.name}: isDefault`);
      eq(r.area, d?.area ?? null, `${r.name}: area`);
      eq(r.matchesDefault, d ? true : null, `${r.name}: matchesDefault`);
    }
    const one = await api('GET', `/api/roles/${byName.Auditor.id}`, admin);
    eq(`${one.area} ${one.isDefault} ${one.matchesDefault} ${one.permissions.length}`, `Oversight true true ${EXPECTED_ROLE_CLAIMS.Auditor}`, 'GET /api/roles/{id}');
    const mine = await api('GET', `/api/employees/${f.users.cook.id}/roles`, admin);
    eq(mine.find((r) => r.name === 'Cook')?.area, 'Kitchen', 'GET /api/employees/{id}/roles');
  });

  await s.proof(2, 'Each of the 15 roles: 200 on its own screens, 403 on every other job\'s', async () => {
    eq(Object.keys(OPENS).sort().join(), names.join(), 'a row per role');
    const all = [];
    for (const name of present) {
      const token = name === 'Admin' ? admin : await userToken(admin, await lastingUser(admin, name, name));
      tokens[name] = token;
      const wrong = (await Promise.all(Object.entries(SCREENS).map(async ([key, path]) => {
        const want = OPENS[name].includes(key) ? 200 : 403;
        const { status } = await request('GET', path, { token });
        return status === want ? null : `${path} ${status} (want ${want})`;
      }))).filter(Boolean);
      log(`rr 2: ${name} opens ${OPENS[name].length} of ${Object.keys(SCREENS).length}${wrong.length ? ` - WRONG: ${wrong.join('; ')}` : ''}`);
      all.push(...wrong.map((w) => `${name}: ${w}`));
    }
    eq(all.join('; '), '', 'wrong answers');
  });

  await s.proof(3, 'The three module settings permissions gate their own routes only; Settings.Update opens none of them', async () => {
    const role = await lastingRole(admin, 'KPROOF_RR_ONE', []);
    const user = await lastingUser(admin, 'one', 'KPROOF_RR_ONE');
    const count = Object.values(MODULE_ROUTES).flat().length;
    for (const held of [...Object.keys(MODULE_ROUTES), 'Settings.Update']) {
      await api('PUT', `/api/roles/${role}/permissions`, admin, { permissions: [held] });
      const token = await userToken(admin, user);
      const wrong = (await Promise.all(Object.entries(MODULE_ROUTES).flatMap(([gate, routes]) => routes.map(async ([method, path]) => {
        const { status } = await request(method, path, { token, body: method === 'GET' ? undefined : {} });
        const fine = gate === held ? (method === 'GET' ? status === 200 : [400, 404].includes(status)) : status === 403;
        return fine ? null : `${method} ${path} ${status}`;
      })))).filter(Boolean);
      const { status } = await request('GET', '/api/settings/password-policy', { token });
      log(`rr 3: ${held} over ${count} routes, wrong ${wrong.length}; password policy ${status}`);
      eq(wrong.join('; '), '', held);
      eq(status, held === 'Settings.Update' ? 200 : 403, `${held}: the password policy stays on Settings.*`);
    }
  });

  await s.proof(4, 'restore-defaults puts a changed role back; 404 for another role, 403 without AssignPermissions; Admin keeps AssignPermissions', async () => {
    const id = byName.BeneficiaryOfficer.id;
    const read = () => api('GET', `/api/roles/${id}`, admin);
    try {
      await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: ['Inventory.Beneficiaries.View', 'Finance.Loans.View'] });
      eq((await read()).matchesDefault, false, 'changed');
      await expectError('POST', `/api/roles/${id}/restore-defaults`, tokens.HR, undefined, 403);
      eq((await read()).matchesDefault, false, 'the refused call changed nothing');
    } finally {
      await api('POST', `/api/roles/${id}/restore-defaults`, admin, undefined, [204]);
    }
    const after = await read();
    eq(after.permissions.toSorted().join(), catalog.BeneficiaryOfficer.permissions.toSorted().join(), 'restored');
    eq(after.matchesDefault, true, 'matches again');
    await expectError('POST', `/api/roles/${await roleId(admin, 'KPROOF_RR_ONE')}/restore-defaults`, admin, undefined, 404, 'Role.NotFound');
    await expectError('POST', `/api/roles/${ID}/restore-defaults`, admin, undefined, 404, 'Role.NotFound');
    await api('POST', `/api/roles/${byName.Admin.id}/restore-defaults`, admin, undefined, [204]);
    ok((await api('GET', `/api/roles/${byName.Admin.id}`, admin)).permissions.includes('Identity.Roles.AssignPermissions'), 'Admin keeps AssignPermissions');
  });

  await s.proof(5, 'HR reads the roles and gives only HR, Manager and Employee; every other role is refused', async () => {
    const target = await lastingUser(admin, 'target', 'Employee');
    eq((await api('GET', '/api/roles', tokens.HR)).length, roles.length + (byName.KPROOF_RR_ONE ? 0 : 1), 'HR lists every role');
    await expectError('PUT', `/api/roles/${byName.Employee.id}/permissions`, tokens.HR, { permissions: [] }, 403);
    const given = [];
    for (const name of present.filter((n) => n !== 'Employee')) {
      const r = await attempt('POST', `/api/employees/${target.id}/roles/${byName[name].id}`, tokens.HR);
      if (r.status < 300) { given.push(name); await api('DELETE', `/api/employees/${target.id}/roles/${byName[name].id}`, admin); }
      else eq(r.status, 403, `${name} refused`);
    }
    eq(given.sort().join(), 'HR,Manager', 'what HR could give besides Employee');
  });

  await s.proof(6, 'The Auditor only reads: no writing permission, no health, attachments or family export', async () => {
    const held = catalog.Auditor.permissions;
    const writes = held.filter((p) => !/\.(View|Export)$/.test(p) && p !== 'Finance.Funds.AllFunds');
    eq(writes.join(), '', 'permissions that change data');
    for (const p of ['Inventory.Beneficiaries.Members.Health', 'Inventory.Beneficiaries.Attachments.View', 'Inventory.Beneficiaries.Export']) ok(!held.includes(p), `${p} is left out`);
    const views = (await api('GET', '/api/permissions/catalog', admin)).map((p) => p.permission).filter((p) => p.endsWith('.View') && !held.includes(p));
    eq(views.join(), 'Inventory.Beneficiaries.Attachments.View', 'the only View it lacks');
    for (const [method, path] of [['POST', '/api/families'], ['POST', '/api/finance/funds'], ['POST', '/api/inventory/warehouses'], ['POST', '/api/kitchen/meals'], ['POST', '/api/employees'], ['POST', '/api/suppliers']]) {
      const { status } = await request(method, path, { token: tokens.Auditor ?? fail('no auditor token'), body: {} });
      eq(status, 403, `${method} ${path}`);
    }
  });

  await s.proof(7, 'The role reads count members and permissions (implied included); a member carries the department and mayOpen', async () => {
    const list = Object.fromEntries((await api('GET', '/api/roles', admin)).map((r) => [r.name, r]));
    // Worked by hand: the finance manager holds 27 (docs modules/hr/roles.md); Admin holds the whole catalog; managing the
    // families' attachments implies seeing them, which implies seeing the families.
    eq(list.FinanceManager.permissionCount, 27, 'FinanceManager: permissions');
    eq(list.Admin.permissionCount, EXPECTED_CATALOG, 'Admin: permissions');
    const chain = await lastingRole(admin, 'KPROOF_RR_CHAIN', ['Inventory.Beneficiaries.Attachments.Manage']);
    const counted = (await api('GET', '/api/roles', admin)).find((r) => r.id === chain);
    eq(`${counted.permissionCount} ${counted.memberCount}`, '3 0', 'a two-step chain, and a role nobody holds');
    const one = await api('GET', `/api/roles/${chain}`, admin);
    eq(one.permissions.join(), 'Inventory.Beneficiaries.Attachments.Manage', 'permissions stays what was given');
    eq(one.effectivePermissions.join(), 'Inventory.Beneficiaries.Attachments.Manage,Inventory.Beneficiaries.Attachments.View,Inventory.Beneficiaries.View', 'effectivePermissions');

    const reads = await lastingRole(admin, 'KPROOF_RR_READS', ['Identity.Roles.View']);
    const plain = await lastingUser(admin, 'reads', 'KPROOF_RR_READS');
    const manager = await lastingUser(admin, 'readsmanager', 'Manager');
    await api('POST', `/api/employees/${manager.id}/roles/${reads}`, admin);
    const members = async (token) => (await api('GET', `/api/roles/${reads}/members`, token)).toSorted((a, b) => a.employeeId.localeCompare(b.employeeId));
    const opens = async (token) => (await members(token)).filter((m) => m.mayOpen).map((m) => m.employeeId).join();
    const all = await members(admin);
    eq(all.map((m) => m.employeeId).join(), [plain.id, manager.id].toSorted().join(), 'the members');
    eq((await api('GET', '/api/roles', admin)).find((r) => r.id === reads).memberCount, 2, 'memberCount');
    const file = await api('GET', `/api/employees/${plain.id}`, admin);
    ok(file.departmentNameAr, 'the person has a department');
    eq(all.find((m) => m.employeeId === plain.id).departmentNameAr, file.departmentNameAr, 'departmentNameAr');
    eq(await opens(admin), all.map((m) => m.employeeId).join(), 'Admin may open both');
    // mayOpen says what GET /api/employees/{id} answers.
    for (const [who, user, want] of [['a reader of roles only', plain, ''], ['a manager of no department', manager, manager.id]]) {
      const token = await userToken(admin, user);
      eq(await opens(token), want, `${who}: may open`);
      for (const m of all) eq((await request('GET', `/api/employees/${m.employeeId}`, { token })).status === 200, m.employeeId === want, `${who}: the file agrees`);
    }
  });

  return s.results;
}
