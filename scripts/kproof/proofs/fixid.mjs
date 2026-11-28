// FIX-I2 / I3 / I4: the identity fixes.
//
//   1  I3: GET /api/audit (Identity.Audit.View, Admin) is paged with X-Total-Count; a Storekeeper is 403; the catalog is 198
//   2  I3: a person's health change - Admin sees HealthNotes in the row; kproof.hr (Audit.View through a short override, no
//      Members.Health) sees the same row without it (the family history's rule)
//   3  I4: GET /api/settings/password-policy; PUT refuses a 3-letter minimum (400) and saves a valid change (204), restored after;
//      the change is in the audit log filtered by actor + entity «Setting»
//   4  I2: the hr user's override lapses; within the job's next minute it is marked swept, the user's security stamp changes,
//      an audit row records the sweep and the token issued while it was live is refused (401)
import { api, adminToken, eq, log, ok, request, roleUser, sleep, sql1, suite, userToken, EXPECTED_CATALOG } from './lib.mjs';

export default async function fixid(f) {
  const s = suite('fixid');
  const admin = f.tokens.admin;
  const adminId = sql1(`select "Id" from hr."AspNetUsers" where "UserName" = '${process.env.AMS_ADMIN_USER ?? 'admin@local'}' or "Email" = '${process.env.AMS_ADMIN_USER ?? 'admin@local'}' limit 1`);
  const hr = roleUser('HR');
  const sk = roleUser('Storekeeper');

  await s.proof('1', 'I3: /api/audit is paged with X-Total-Count; a Storekeeper is 403; the catalog is 198', async () => {
    const res = await fetch(`${process.env.AMS_API_URL ?? 'http://localhost:5280'}/api/audit?page=0&pageSize=5`, { headers: { Authorization: `Bearer ${admin}` } });
    eq(res.status, 200, 'admin');
    const rows = await res.json();
    ok(Array.isArray(rows) && rows.length <= 5, 'a page of at most 5');
    const total = Number(res.headers.get('x-total-count'));
    ok(total >= rows.length && total > 0, `X-Total-Count ${total}`);
    const skToken = await userToken(admin, sk);
    eq((await request('GET', '/api/audit', { token: skToken })).status, 403, 'storekeeper');
    const catalog = await api('GET', '/api/permissions/catalog', admin);
    eq(catalog.length, EXPECTED_CATALOG, 'catalog'); ok(catalog.some((p) => p.permission === 'Identity.Audit.View'), 'Identity.Audit.View declared');
  });

  // The hr user gets Identity.Audit.View for ~80 s (proof 4 watches it lapse).
  const expiresAt = new Date(Date.now() + 80_000).toISOString();
  await api('POST', `/api/employees/${hr.id}/permissions/grant`, admin, { permission: 'Identity.Audit.View', reason: 'KPROOF fixid: lapses in 80 s', expiresAt }, [200, 204]);
  const stampBefore = sql1(`select "SecurityStamp" from hr."AspNetUsers" where "Id" = '${hr.id}'`);
  const hrToken = await userToken(admin, hr);

  await s.proof('2', 'I3: Admin sees a person\'s HealthNotes in the log; the hr user (no Members.Health) sees the row without it', async () => {
    const [pid, fid] = sql1(`select b."Id" || '|' || b."FamilyId" from ben."Beneficiaries" b where b."FullNameAr" like 'KPROOF%' order by b."CreatedAtUtc" desc limit 1`).split('|');
    const person = await api('GET', `/api/families/${fid}/beneficiaries/${pid}`, admin);
    const note = `KPROOF-fixid ${Date.now()}`;
    await api('PUT', `/api/families/${fid}/beneficiaries/${pid}`, admin, { ...person, healthNotes: note }, [204]);
    const q = `/api/audit?actorId=${adminId}&entityName=Beneficiary&page=0&pageSize=20`;
    const mine = (await api('GET', q, admin)).find((x) => x.entityId === pid && JSON.stringify(x.newValues ?? {}).includes(note));
    ok(mine, 'admin: the row with the new HealthNotes'); ok(mine.changedColumns.includes('HealthNotes'), 'admin: HealthNotes column');
    const theirs = (await api('GET', q, hrToken)).find((x) => x.id === mine.id);
    ok(theirs, 'hr: the same row'); ok(!theirs.changedColumns.includes('HealthNotes'), 'hr: no HealthNotes column');
    ok(!JSON.stringify(theirs.newValues ?? {}).includes(note), 'hr: no HealthNotes value');
  });

  await s.proof('3', 'I4: the policy is read and validated; a valid change saves and shows in the log', async () => {
    const before = await api('GET', '/api/settings/password-policy', admin);
    const body = ({ minLength, requireUppercase, requireLowercase, requireDigit, requireSymbol, maxAgeDays, historyCount }) =>
      ({ minLength, requireUppercase, requireLowercase, requireDigit, requireSymbol, maxAgeDays, historyCount });
    const bad = await request('PUT', '/api/settings/password-policy', { token: admin, body: { ...body(before), minLength: 3 } });
    eq(bad.status, 400, 'minLength 3');
    await api('PUT', '/api/settings/password-policy', admin, { ...body(before), historyCount: before.historyCount === 6 ? 7 : 6 }, [204]);
    const after = await api('GET', '/api/settings/password-policy', admin);
    ok(after.historyCount !== before.historyCount && after.modifiedByNameAr, 'saved, with who');
    const rows = await api('GET', `/api/audit?actorId=${adminId}&entityName=Setting&page=0&pageSize=5`, admin);
    ok(rows.some((x) => JSON.stringify(x.newValues ?? {}).includes(String(after.historyCount))), 'the Setting change is in the log');
    await api('PUT', '/api/settings/password-policy', admin, body(before), [204]);
    eq((await api('GET', '/api/settings/password-policy', admin)).historyCount, before.historyCount, 'restored');
    eq((await request('PUT', '/api/settings/password-policy', { token: hrToken, body: body(before) })).status, 403, 'hr without Settings.Update');
  });

  await s.proof('4', 'I2: the lapsed override is swept within a minute, the stamp is bumped, an audit row records it, the old token is refused', async () => {
    ok((await request('GET', '/api/audit?page=0&pageSize=1', { token: hrToken })).status === 200, 'hr token works while the override is live');
    const wait = Date.parse(expiresAt) - Date.now();
    if (wait > 0) await sleep(wait);
    let swept = 'f';
    for (let i = 0; i < 40 && swept !== 't'; i++) {
      await sleep(5000);
      swept = sql1(`select "ExpirySwept" from hr.user_permission_overrides where "UserId" = '${hr.id}' and "Permission" = 'Identity.Audit.View'`);
    }
    eq(swept, 't', 'swept');
    ok(sql1(`select "SecurityStamp" from hr."AspNetUsers" where "Id" = '${hr.id}'`) !== stampBefore, 'security stamp bumped');
    const auditRow = sql1(`select count(*) from shared.audit_logs where entity_name = 'UserPermissionOverride' and changed_columns ? 'ExpirySwept' and user_id is null
      and timestamp > now() - interval '5 minutes'`);
    ok(Number(auditRow) >= 1, 'audit row for the sweep');
    const status = (await request('GET', '/api/me', { token: hrToken })).status;
    eq(status, 401, 'the token minted while the override was live');
    const fresh = await adminToken();
    ok(fresh, 'admin unaffected');
    log(`  swept after the lapse; /api/me with the old hr token -> ${status}`);
  });

  // The sweep bumped the hr user's security stamp (that is I2): the fixture's own hr token is stale now - refresh it so the
  // runners after this one (fin10's 403 checks) don't read 401 stamp_mismatch.
  if (f.users?.hr && f.tokens?.hr) f.tokens.hr = await userToken(admin, f.users.hr);
  return s.results;
}
