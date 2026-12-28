// Deleting a role (association_docs#186, choice 9): none of the 15 default roles, no role with members. Proofs:
//   1  each of the 15 default roles is refused with its own Arabic reason, whether or not anyone holds it, and is still as it was
//   2  an added role with a member is refused with the other reason, and the person keeps it
//   3  an empty added role is deleted with its permissions; it is then 404
//   4  HR and a department manager are refused by the route (403)
//   5  the code name of each of the 15 default roles is fixed (owner, 2026-12-28), a change of letter case included; its Arabic
//      name and description can be changed (and are put back); an added role is renamed
// The roles proofs 2-5 make are KPROOF- roles of this run. Deleting an added role is what this route does (a role has no status to
// turn off), so they are the one thing here that is deleted.
import { api, eq, EXPECTED_ROLE_CLAIMS, log, ok, sql1, suite, userToken } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { giveRole, newDepartment, newEmployee, newUser, setManager } from './rvlib.mjs';

const DEFAULT = 'Role.DefaultRoleCannotBeDeleted';
const MEMBERS = 'Role.HasMembers';
const ARABIC = /[\u0600-\u06FF]/;
const list = (admin) => api('GET', '/api/roles', admin);

export default async function hrdelrole(f) {
  const s = suite('hrdelrole');
  const { admin, hr } = f.tokens;
  let made = 0;
  /** An added role holding one permission. Returns { id, name }. */
  const addedRole = async () => {
    const tag = `${f.tag}-${++made}`;
    const name = `KPROOF-DEL-${tag}`;
    const { id } = await api('POST', '/api/roles', admin, { name, nameAr: `KPROOF-دور للحذف ${tag}`, description: 'KPROOF #186' }, [201]);
    await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: ['HR.Departments.View'] });
    return { id, name };
  };
  const claims = (id) => Number(sql1(`select count(*) from hr."AspNetRoleClaims" where "RoleId" = '${id}'`));

  await s.proof(1, 'Each of the 15 default roles is refused and still there', async () => {
    const before = await list(admin);
    const names = Object.keys(EXPECTED_ROLE_CLAIMS);
    eq(names.length, 15, 'default roles');
    eq(before.filter((r) => r.isDefault).map((r) => r.name).toSorted().join(), names.toSorted().join(), 'the roles the API calls default');
    // The first one that is not refused stops the proof.
    for (const name of names) {
      const role = before.find((r) => r.name === name);
      const refusal = await expectError('DELETE', `/api/roles/${role.id}`, admin, undefined, 409, DEFAULT);
      ok(ARABIC.test(refusal.detail), `${name}: the reason is Arabic: ${refusal.detail}`);
      eq(JSON.stringify((await list(admin)).find((r) => r.name === name)), JSON.stringify(role), `${name}: as it was`);
    }
    log(`hrdelrole 1: ${before.filter((r) => r.isDefault && r.memberCount === 0).length} of them have no members`);
  });

  await s.proof(2, 'An added role with a member is refused, and the person keeps it', async () => {
    const role = await addedRole();
    const person = await newEmployee(admin, 'colleague');
    await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, admin);
    await giveRole(admin, person.id, role.name);
    const refusal = await expectError('DELETE', `/api/roles/${role.id}`, admin, undefined, 409, MEMBERS);
    ok(ARABIC.test(refusal.detail), `the reason is Arabic: ${refusal.detail}`);
    eq((await list(admin)).find((r) => r.id === role.id)?.memberCount, 1, 'still there, with its member');
    ok((await api('GET', `/api/employees/${person.id}/roles`, admin)).some((r) => r.id === role.id), 'the person holds it');
    await api('DELETE', `/api/employees/${person.id}/roles/${role.id}`, admin, undefined, [204]);
    await api('DELETE', `/api/roles/${role.id}`, admin, undefined, [204]);
    ok(!(await list(admin)).some((r) => r.id === role.id), 'deleted once nobody holds it');
  });

  await s.proof(3, 'An empty added role is deleted with its permissions', async () => {
    const role = await addedRole();
    eq(claims(role.id), 1, 'its permission');
    await api('DELETE', `/api/roles/${role.id}`, admin, undefined, [204]);
    ok(!(await list(admin)).some((r) => r.id === role.id), 'not in the list');
    eq(claims(role.id), 0, 'its permission is gone');
    await expectError('GET', `/api/roles/${role.id}`, admin, undefined, 404, 'Role.NotFound');
    await expectError('DELETE', `/api/roles/${role.id}`, admin, undefined, 404, 'Role.NotFound');
  });

  await s.proof(4, 'HR and a department manager may delete none', async () => {
    const role = await addedRole();
    const department = await newDepartment(admin, 'حذف الأدوار');
    const boss = await newUser(admin, 'manager', ['Manager'], { departmentId: department });
    await setManager(admin, department, boss.id);
    const manager = await userToken(admin, boss); // becoming the manager ends the earlier sign-in
    const accountant = (await list(admin)).find((r) => r.name === 'Accountant');
    for (const token of [hr, manager]) {
      for (const { id } of [role, accountant]) await expectError('DELETE', `/api/roles/${id}`, token, undefined, 403);
    }
    ok((await list(admin)).some((r) => r.id === role.id), 'still there');
    await api('DELETE', `/api/roles/${role.id}`, admin, undefined, [204]);
  });

  await s.proof(5, 'The code name of a default role is fixed; its Arabic name and description are not; an added role is renamed', async () => {
    const put = (id, body, expected = [204]) => api('PUT', `/api/roles/${id}`, admin, body, expected);
    const now = async (id) => JSON.stringify((await list(admin)).find((r) => r.id === id));
    const before = await list(admin);
    for (const name of Object.keys(EXPECTED_ROLE_CLAIMS)) {
      const role = before.find((r) => r.name === name);
      const { id, nameAr, description } = role;
      for (const other of [`KPROOF-${name}-${f.tag}`, name.toLowerCase()]) {
        const refusal = await expectError('PUT', `/api/roles/${id}`, admin, { name: other, nameAr: 'KPROOF', description: 'KPROOF' }, 409, 'Role.DefaultRoleCodeIsFixed');
        ok(ARABIC.test(refusal.detail), `${name}: the reason is Arabic: ${refusal.detail}`);
        eq(await now(id), JSON.stringify(role), `${name}: as it was, the Arabic name and description too`);
      }
      try {
        const changed = { nameAr: `KPROOF-${nameAr}`, description: 'KPROOF وصف' };
        await put(id, { name, ...changed });
        eq(await now(id), JSON.stringify({ ...role, ...changed }), `${name}: the Arabic name and description changed, nothing else`);
      } finally {
        await put(id, { name, nameAr, description });
      }
      eq(await now(id), JSON.stringify(role), `${name}: put back`);
    }
    const added = await addedRole();
    const renamed = `${added.name}-NEW`;
    await put(added.id, { name: renamed, nameAr: 'KPROOF-دور', description: null });
    eq((await list(admin)).find((r) => r.id === added.id).name, renamed, 'an added role is renamed');
    await expectError('PUT', `/api/roles/${added.id}`, admin, { name: 'Cook', nameAr: null, description: null }, 409, 'Role.DuplicateName');
    await api('DELETE', `/api/roles/${added.id}`, admin, undefined, [204]);
  });

  return s.results;
}
