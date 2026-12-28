// «كل ما يستطيع فعله» (association_docs#181): GET /api/employees/{id}/permissions/map names the roles behind a permission in Arabic.
// Proofs:
//   1  two roles, an exception and a denial: grantingRoleNamesAr = the nameAr of GET /api/roles for each of grantingRoles, in the
//      same order, for the Admin and HR; the denied permission still names its roles, the exception names none
//   2  a role with no Arabic name is named by its name (an old row: the API requires one now, association_docs#186)
// Fresh KPROOF-RV people per run (rvlib.mjs); one lasting added role.
import { api, eq, log, ok, sql, suite } from './lib.mjs';
import { giveRole, newEmployee } from './rvlib.mjs';

const [DENIED, GIVEN] = ['Inventory.Stock.View', 'HR.Departments.View'];
const ROLE = 'KPROOF-HRMAP-ADDED';
const map = async (token, id) => (await api('GET', `/api/employees/${id}/permissions/map`, token)).permissions;

/** Someone who may hold a role: the sign-in was granted once. */
async function person(admin) {
  const emp = await newEmployee(admin, 'colleague');
  await api('POST', `/api/employees/${emp.id}/access/grant-with-generated-password`, admin);
  return emp;
}

export default async function hrmap(f) {
  const s = suite('hrmap');
  const { admin, hr } = f.tokens;

  await s.proof(1, 'Each granting role has the Arabic name of GET /api/roles, in the same order', async () => {
    const { id } = await person(admin);
    for (const role of ['Storekeeper', 'InventoryManager']) await giveRole(admin, id, role);
    const exception = (kind, permission) => api('POST', `/api/employees/${id}/permissions/${kind}`, admin, { permission, reason: 'KPROOF #181', expiresAt: null }, [204]);
    await exception('grant', GIVEN);
    await exception('deny', DENIED);
    for (const [who, token] of [['Admin', admin], ['HR', hr]]) {
      const nameAr = Object.fromEntries((await api('GET', '/api/roles', token)).map((r) => [r.name, r.nameAr]));
      const rows = await map(token, id);
      for (const p of rows) {
        ok(Array.isArray(p.grantingRoleNamesAr), `${who}: ${p.permission}: a list`);
        eq(p.grantingRoleNamesAr.join(' | '), p.grantingRoles.map((r) => nameAr[r]).join(' | '), `${who}: ${p.permission}`);
      }
      const of = (permission) => rows.find((p) => p.permission === permission);
      const both = rows.filter((p) => p.grantingRoleNamesAr.length === 2).length;
      log(`hrmap 1: ${who}: ${rows.length} permissions, ${both} from both roles`);
      ok(both > 0, `${who}: a permission from both roles`);
      eq(`${of(DENIED).overrideState} ${of(DENIED).isGranted}`, 'Denied false', `${who}: the denied one`);
      eq(of(DENIED).grantingRoleNamesAr.toSorted().join(), [nameAr.Storekeeper, nameAr.InventoryManager].toSorted().join(), `${who}: and still both roles`);
      eq(`${of(GIVEN).overrideState} ${of(GIVEN).isGranted} ${of(GIVEN).grantingRoleNamesAr.length}`, 'Granted true 0', `${who}: the exception comes from no role`);
    }
  });

  await s.proof(2, 'A role with no Arabic name is named by its name', async () => {
    const [arabic, description] = ['KPROOF-دور الخريطة', 'KPROOF HR'];
    const id = (await api('GET', '/api/roles', admin)).find((r) => r.name === ROLE)?.id
      ?? (await api('POST', '/api/roles', admin, { name: ROLE, nameAr: arabic, description }, [201])).id;
    await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: [GIVEN] });
    const holder = await person(admin);
    await giveRole(admin, holder.id, ROLE);
    const shown = async () => (await map(admin, holder.id)).find((p) => p.permission === GIVEN).grantingRoleNamesAr.join();
    const setNameAr = (nameAr) => api('PUT', `/api/roles/${id}`, admin, { name: ROLE, nameAr, description }, [204]);
    try {
      sql(`update hr."AspNetRoles" set "NameAr" = null where "Id" = '${id}'`);
      eq(await shown(), ROLE, 'without an Arabic name');
    } finally {
      await setNameAr(arabic);
    }
    eq(await shown(), arabic, 'with one');
  });

  return s.results;
}
