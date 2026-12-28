// Deleting a role (association_docs#186, choice 9): none of the 15 default roles, no role with members. Proofs:
//   1  each of the 15 default roles is refused with its own Arabic reason, whether or not anyone holds it, and is still as it was
//   2  an added role with a member is refused with the other reason, and the person keeps it
//   3  an empty added role is deleted with its permissions; it is then 404
//   4  HR and a department manager are refused by the route (403)
//   5  the code name of each of the 15 default roles is fixed (owner, 2026-12-28), a change of letter case included; its Arabic
//      name and description can be changed (and are put back); an added role is renamed
//   6  a used Arabic name is refused on create and on edit, spaces around it or not; a missing one is refused; a role keeps its own
//   7  giving a role and deleting it exclude each other: a delete waits for a membership being written, then is refused; sent
//      together, either the person has the role or the role is gone, never both accepted
// The roles made here are KPROOF- roles of this run, and they stay. Only proofs 2, 3 and 7 delete one: deleting is what they prove.
import { psqlSpawn } from '../../lib/psql.mjs';
import { api, DB, eq, EXPECTED_ROLE_CLAIMS, log, ok, sql1, suite, userToken, waitFor } from './lib.mjs';
import { expectError } from './finlib.mjs';
import { attempt, giveRole, newDepartment, newEmployee, newUser, setManager } from './rvlib.mjs';

const DEFAULT = 'Role.DefaultRoleCannotBeDeleted';
const MEMBERS = 'Role.HasMembers';
const USED = 'Role.DuplicateNameAr';
const ARABIC = /[\u0600-\u06FF]/;
const list = (admin) => api('GET', '/api/roles', admin);

export default async function hrdelrole(f) {
  const s = suite('hrdelrole');
  const { admin, hr } = f.tokens;
  let made = 0;
  /** An added role holding one permission. Returns { id, name, nameAr }. */
  const addedRole = async () => {
    const tag = `${f.tag}-${++made}`;
    const [name, nameAr] = [`KPROOF-DEL-${tag}`, `KPROOF-دور للحذف ${tag}`];
    const { id } = await api('POST', '/api/roles', admin, { name, nameAr, description: 'KPROOF #186' }, [201]);
    await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: ['HR.Departments.View'] });
    return { id, name, nameAr };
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
    await put(added.id, { name: renamed, nameAr: `${added.nameAr} معدل`, description: null });
    eq((await list(admin)).find((r) => r.id === added.id).name, renamed, 'an added role is renamed');
    await expectError('PUT', `/api/roles/${added.id}`, admin, { name: 'Cook', nameAr: added.nameAr, description: null }, 409, 'Role.DuplicateName');
  });

  await s.proof(6, 'A used Arabic name is refused, a missing one too; a role keeps its own', async () => {
    const [first, second] = [await addedRole(), await addedRole()];
    const cook = (await list(admin)).find((r) => r.name === 'Cook').nameAr;
    const row = async () => JSON.stringify((await list(admin)).find((r) => r.id === second.id));
    const before = await row();
    const NEW = `KPROOF-DEL-${f.tag}-USED`;
    for (const [method, path, name] of [['POST', '/api/roles', NEW], ['PUT', `/api/roles/${second.id}`, second.name]]) {
      for (const nameAr of [first.nameAr, `  ${first.nameAr} `, cook]) {
        const refusal = await expectError(method, path, admin, { name, nameAr, description: null }, 409, USED);
        ok(ARABIC.test(refusal.detail), `${method}: the reason is Arabic: ${refusal.detail}`);
      }
      for (const nameAr of [undefined, null, '', '   ']) {
        const refusal = await expectError(method, path, admin, { name, nameAr, description: null }, 400);
        ok(JSON.stringify(refusal.errors).includes('اسم الدور بالعربية مطلوب.'), `${method} ${JSON.stringify(nameAr)}: ${JSON.stringify(refusal.errors)}`);
      }
    }
    ok(!(await list(admin)).some((r) => r.name === NEW), 'no role was made');
    eq(await row(), before, 'the edited role is as it was');
    await api('PUT', `/api/roles/${second.id}`, admin, { name: second.name, nameAr: ` ${second.nameAr} `, description: 'KPROOF وصف' }, [204]);
    const kept = (await list(admin)).find((r) => r.id === second.id);
    eq(`${kept.nameAr} / ${kept.description}`, `${second.nameAr} / KPROOF وصف`, 'its own name, saved without the spaces');
  });

  await s.proof(7, 'Giving a role and deleting it exclude each other', async () => {
    const person = await newEmployee(admin, 'colleague');
    await api('POST', `/api/employees/${person.id}/access/grant-with-generated-password`, admin);
    const holds = async (role) => (await api('GET', `/api/employees/${person.id}/roles`, admin)).some((r) => r.id === role.id);

    // A membership written but not committed; the holder commits once the delete waits for it.
    const role = await addedRole();
    const key = Math.floor(Math.random() * 1e9) + 1;
    const waiting = `select count(*) from pg_locks where not granted and locktype = 'transactionid' and transactionid = pg_current_xact_id()::xid`;
    const holder = psqlSpawn(['-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-Atc', `begin;
      insert into hr."AspNetUserRoles" ("UserId", "RoleId") values ('${person.id}', '${role.id}');
      select pg_advisory_xact_lock(${key});
      do $w$ begin
        for i in 1..200 loop exit when (${waiting}) > 0; perform pg_sleep(0.05); end loop;
        if (${waiting}) = 0 then raise exception 'the delete never waited'; end if;
      end $w$; commit;`]);
    const done = new Promise((resolve) => holder.on('exit', resolve));
    await waitFor(() => sql1(`select count(*) from pg_locks where locktype = 'advisory' and granted and objid = ${key}`) !== '0', 'the membership is written', 20000);
    await expectError('DELETE', `/api/roles/${role.id}`, admin, undefined, 409, MEMBERS);
    eq(await done, 0, 'the holder');
    ok(await holds(role), 'the person has the role');

    const outcomes = [];
    for (let round = 0; round < 6; round++) {
      const raced = await addedRole();
      const give = () => attempt('POST', `/api/employees/${person.id}/roles/${raced.id}`, admin);
      const remove = () => attempt('DELETE', `/api/roles/${raced.id}`, admin);
      const [given, deleted] = round % 2 === 0
        ? await Promise.all([give(), remove()])
        : (await Promise.all([remove(), give()])).toReversed();
      const outcome = `${given.status} ${given.code ?? '-'} / ${deleted.status} ${deleted.code ?? '-'}`;
      outcomes.push(outcome);
      ok([`204 - / 409 ${MEMBERS}`, '404 Role.NotFound / 204 -'].includes(outcome), `round ${round}: given / deleted: ${outcome}`);
      eq(await holds(raced), given.status === 204, `round ${round}: the person has the role`);
    }
    log(`hrdelrole 7: ${outcomes.join('; ')}`);
  });

  return s.results;
}
