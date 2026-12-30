// Two people change the same role (association_docs#265): a save made on an older state of it is refused, never applied over the
// newer one. GET /api/roles/{id} says `version`; a save sends it back in If-Match and answers the new one in ETag. Proofs:
//   1  two saves of the permissions from the same version: the second is refused in Arabic, and the role keeps what the first one
//      added and nothing of the second; sent at the same moment, exactly one is accepted
//   2  restoring a default role from a version older than a change to it is refused and keeps that change; from the current one it works
//   3  a save on the current version works and answers the next one; without a version it works as before; a save that changes
//      nothing keeps the version
//   4  a new name or description moves the version too, and is refused itself on an older one
//   5  a second role with a used Arabic name is refused; so are a create and a rename that lose a race to it: the database refuses
//      them, with the same answer
//   6  a create answers the new role's version (#275): the first save can name it without reading the role, and is refused when
//      someone changed the new role in between
// The same person sends both saves: the version is about the role, not about who saves. The roles made here are KPROOF- roles of
// this run, and they stay. The default role of proof 2 is restored even when a step fails.
import { randomUUID } from 'node:crypto';
import { API_URL } from '../../lib/ams-client.mjs';
import { psqlSpawn } from '../../lib/psql.mjs';
import { api, DB, eq, log, ok, sql1, suite, waitFor } from './lib.mjs';

const STALE = '409 Role.Stale';
const USED = '409 Role.DuplicateNameAr';
const ARABIC = /[\u0600-\u06FF]/;
const [VIEW, BY_B, BY_A] = ['HR.Departments.View', 'HR.Employees.View', 'Identity.Roles.View'];

export default async function hrstale(f) {
  const s = suite('hrstale');
  const { admin } = f.tokens;
  let made = 0;

  /** One write; `version` goes in If-Match, and without one no header is sent. `said` is the status with the error code. */
  const send = async (method, path, body, version) => {
    const headers = { Accept: 'application/json', Authorization: `Bearer ${admin}` };
    if (body !== undefined) headers['Content-Type'] = 'application/json; charset=utf-8';
    if (version !== undefined) headers['If-Match'] = `"${version}"`;
    const res = await fetch(API_URL + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await res.text();
    const data = text ? JSON.parse(text) : null;
    return { said: `${res.status} ${data?.title ?? ''}`.trim(), detail: data?.detail ?? '', id: data?.id, next: res.headers.get('etag')?.replaceAll('"', '') };
  };
  const read = (id) => api('GET', `/api/roles/${id}`, admin);
  const save = (id, permissions, version) => send('PUT', `/api/roles/${id}/permissions`, { permissions }, version);
  const restore = (id, version) => send('POST', `/api/roles/${id}/restore-defaults`, undefined, version);
  const joined = (names) => [...names].toSorted().join();
  const holds = async (id, want, what) => eq(joined((await read(id)).permissions), joined(want), what);
  /** The read gives a version that can be sent back: without this, a refusal could be of no version at all. */
  const versionOf = (role) => {
    ok(typeof role.version === 'string' && role.version.length > 0, `the read gives a version: ${JSON.stringify(role.version)}`);
    return role.version;
  };
  const refusedInArabic = (r, what) => {
    eq(r.said, STALE, what);
    ok(ARABIC.test(r.detail), `${what}: the reason is Arabic: ${r.detail}`);
  };
  /** An added role holding one permission, as it is read. */
  const addedRole = async () => {
    const tag = `${f.tag}-${++made}`;
    const { id } = await api('POST', '/api/roles', admin, { name: `KPROOF-STALE-${tag}`, nameAr: `KPROOF-دور متزامن ${tag}`, description: 'KPROOF #265' }, [201]);
    await api('PUT', `/api/roles/${id}/permissions`, admin, { permissions: [VIEW] });
    return read(id);
  };

  await s.proof(1, 'Two saves from the same version: the second is refused and undoes nothing', async () => {
    const opened = await addedRole(); // both have the page open on this
    eq((await save(opened.id, [VIEW, BY_B], opened.version)).said, '204', 'B saves');
    const late = await save(opened.id, [VIEW, BY_A], opened.version);
    refusedInArabic(late, 'A saves from the older version');
    log(`hrstale 1: «${late.detail}»`);
    await holds(opened.id, [VIEW, BY_B], 'what B added is there, what A changed is not');
    versionOf(opened);

    // A looks at the role again and saves on it.
    const again = await read(opened.id);
    eq((await save(opened.id, [...again.permissions, BY_A], versionOf(again))).said, '204', 'A saves after reading it again');
    await holds(opened.id, [VIEW, BY_B, BY_A], 'both changes');

    for (let round = 0; round < 4; round++) {
      const role = await addedRole();
      const both = await Promise.all([save(role.id, [VIEW, BY_B], role.version), save(role.id, [VIEW, BY_A], role.version)]);
      const said = both.map((r) => r.said);
      eq(said.toSorted().join(' / '), `204 / ${STALE}`, `round ${round}: sent together`);
      await holds(role.id, [VIEW, said[0] === '204' ? BY_B : BY_A], `round ${round}: the accepted one`);
    }
  });

  await s.proof(2, 'Restoring a default role from an older version is refused and undoes nothing', async () => {
    const { id } = (await api('GET', '/api/roles', admin)).find((r) => r.name === 'BeneficiaryOfficer');
    const added = 'Finance.Loans.View';
    try {
      eq((await restore(id)).said, '204', 'a known start, with no version');
      const start = await read(id);
      ok(!start.permissions.includes(added), 'setup: it does not have the permission');
      const changed = [...start.permissions, added];
      eq((await save(id, changed, start.version)).said, '204', 'B adds a permission');
      refusedInArabic(await restore(id, start.version), 'A restores from the older version');
      await holds(id, changed, 'what B added is there');
      eq((await restore(id, versionOf(await read(id)))).said, '204', 'A restores after reading it again');
      await holds(id, start.defaultPermissions, 'the default permissions');
    } finally {
      await api('POST', `/api/roles/${id}/restore-defaults`, admin, undefined, [204]);
    }
  });

  await s.proof(3, 'A save on the current version works, and so does one without a version', async () => {
    const role = await addedRole();
    const first = await save(role.id, [VIEW, BY_B], versionOf(role));
    eq(first.said, '204', 'on the version that was read');
    eq(first.next, versionOf(await read(role.id)), 'ETag = the version of the next read');
    ok(first.next !== role.version, 'the version moved');
    const second = await save(role.id, [VIEW], first.next);
    eq(second.said, '204', 'on the ETag of the save before');
    const same = await save(role.id, [VIEW], second.next);
    eq(`${same.said} ${same.next}`, `204 ${second.next}`, 'a save that changes nothing keeps the version');
    const without = await save(role.id, [VIEW, BY_A]);
    eq(without.said, '204', 'without a version');
    await holds(role.id, [VIEW, BY_A], 'saved');
    refusedInArabic(await save(role.id, [VIEW], second.next), 'a save without a version moves it as well');
  });

  await s.proof(4, 'The name and the description: they move the version, and an older one is refused', async () => {
    const role = await addedRole();
    const put = (description, version) => send('PUT', `/api/roles/${role.id}`, { name: role.name, nameAr: role.nameAr, description }, version);
    const first = await put('KPROOF وصف أول', versionOf(role));
    eq(first.said, '204', 'on the current version');
    eq(first.next, versionOf(await read(role.id)), 'ETag = the version of the next read');
    refusedInArabic(await put('KPROOF وصف ثان', role.version), 'a description from the older version');
    eq((await read(role.id)).description, 'KPROOF وصف أول', 'the first one stays');
    refusedInArabic(await save(role.id, [VIEW, BY_A], role.version), 'permissions from before the new description');
    await holds(role.id, [VIEW], 'as they were');
    eq((await put('KPROOF وصف ثالث')).said, '204', 'without a version');
  });

  await s.proof(5, 'A used Arabic name is refused, also when it was free a moment before', async () => {
    const [first, renamed] = [await addedRole(), await addedRole()];
    const create = (nameAr) => send('POST', '/api/roles', { name: `KPROOF-STALE-${f.tag}-${++made}`, nameAr, description: null });
    const rename = (nameAr) => send('PUT', `/api/roles/${renamed.id}`, { name: renamed.name, nameAr, description: null });
    eq((await create(first.nameAr)).said, USED, 'one after the other');

    // A role written but not committed: the check of the API can't see it. Its writer commits once the write under test waits for
    // it, so only the rule in the database can refuse that one. The spaces around the stored name are not part of it.
    const waiting = `select count(*) from pg_locks where not granted and locktype = 'transactionid' and transactionid = pg_current_xact_id()::xid`;
    for (const [what, write] of [['a create', create], ['a rename', rename]]) {
      const tag = `${f.tag}-${++made}`;
      const [name, nameAr] = [`KPROOF-STALE-${tag}`, `KPROOF-RACE-${tag}`];
      const key = Math.floor(Math.random() * 1e9) + 1;
      const holder = psqlSpawn(['-U', 'postgres', '-d', DB, '-v', 'ON_ERROR_STOP=1', '-Atc', `begin;
        insert into hr."AspNetRoles" ("Id", "Name", "NormalizedName", "NameAr", "IsSystemRole")
          values ('${randomUUID()}', '${name}', '${name.toUpperCase()}', ' ${nameAr} ', false);
        select pg_advisory_xact_lock(${key});
        do $w$ begin
          for i in 1..200 loop exit when (${waiting}) > 0; perform pg_sleep(0.05); end loop;
          if (${waiting}) = 0 then raise exception 'the write never waited'; end if;
        end $w$; commit;`]);
      const done = new Promise((resolve) => holder.on('exit', resolve));
      await waitFor(() => sql1(`select count(*) from pg_locks where locktype = 'advisory' and granted and objid = ${key}`) !== '0', 'the other role is written', 20000);
      const lost = await write(nameAr);
      eq(lost.said, USED, `${what} that lost the race`);
      ok(ARABIC.test(lost.detail), `${what}: the reason is Arabic: ${lost.detail}`);
      eq(await done, 0, `${what}: the other writer`);
      eq((await api('GET', '/api/roles', admin)).filter((r) => r.nameAr?.trim() === nameAr).length, 1, `${what}: one role has the name`);
    }
    eq((await read(renamed.id)).nameAr, renamed.nameAr, 'the refused rename changed nothing');
  });

  await s.proof(6, 'A create answers the version of the new role, and a save that names it undoes no change made in between', async () => {
    const create = async () => {
      const tag = `${f.tag}-${++made}`;
      const role = await send('POST', '/api/roles', { name: `KPROOF-STALE-${tag}`, nameAr: `KPROOF-دور منسوخ ${tag}`, description: 'KPROOF #275' });
      eq(role.said, '201', 'the create');
      ok(role.next, `the create answers an ETag: ${JSON.stringify(role.next)}`);
      return role;
    };

    const alone = await create();
    eq(alone.next, versionOf(await read(alone.id)), 'ETag = the version of the next read');
    eq((await save(alone.id, [VIEW, BY_A], alone.next)).said, '204', 'nobody in between: the first save, on the version of the create');
    await holds(alone.id, [VIEW, BY_A], 'saved');

    const shared = await create();
    eq((await save(shared.id, [VIEW, BY_B])).said, '204', 'B changes the new role first');
    refusedInArabic(await save(shared.id, [VIEW, BY_A], shared.next), 'A saves on the version of the create');
    await holds(shared.id, [VIEW, BY_B], 'what B gave it is there, nothing of A');
  });

  return s.results;
}
