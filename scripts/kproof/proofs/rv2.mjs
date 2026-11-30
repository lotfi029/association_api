// RV2 (API review): platform reliability - X-H1, X-M1, X-M3, X-M4 (+HR-L9), X-L1, X-L8. One case per finding: the old
// failure mode refused or contained, and the legitimate path still working. KPROOF data only.

import { API_URL } from '../../lib/ams-client.mjs';
import { adminToken, api, dayOffset, eq, fail, log, MODE, ok, request, roleUser, sleep, sql, sql1, suite, tempPassword, userToken } from './lib.mjs';

import { newDepartment, newEmployee } from './rvlib.mjs';

const POISON_TYPE = 'Kproof.Rv2.Unresolvable, Nowhere';

/** A raw POST that does NOT wait out a 429 (ams-client's request() does) - for the rate-limit proof. */
async function rawPost(path, body) {
  const res = await fetch(API_URL + path, { method: 'POST', headers: { 'Content-Type': 'application/json; charset=utf-8' }, body: JSON.stringify(body) });
  return res.status;
}

const PNG = Uint8Array.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0x0d, 0x49, 0x48, 0x44, 0x52]);
async function uploadProof(token, distributionId, name, bytes) {
  const form = new FormData();
  form.append('file', new Blob([bytes]), name);
  form.append('kind', 'Proof');
  // INV2-S5: a distribution proof is a stock entry attachment.
  const res = await fetch(`${API_URL}/api/inventory/stock-entries/${distributionId}/attachments`, { method: 'POST', headers: { Authorization: `Bearer ${token}` }, body: form });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  log(`  POST /api/inventory/stock-entries/${distributionId}/attachments (${name}) -> ${res.status} ${data?.title ?? ''}`);
  return { status: res.status, data };
}

export default async function rv2(f) {
  const s = suite('rv2');
  f.tokens.admin = await adminToken(); // fresh: the fixture token is ~15 min old by now (helpers read it too)
  const { admin } = f.tokens;
  const hr = await userToken(admin, roleUser('HR'));
  const nudgeDept = await newDepartment(admin, 'RV2 تنبيه');
  const nudgeCode = sql1(`select "Code" from hr.departments where "Id"='${nudgeDept}'`);
  // Any committed command nudges the outbox (DomainEventDispatchDecorator); this one changes nothing.
  const nudge = () => api('PUT', `/api/departments/${nudgeDept}`, admin, { code: nudgeCode, nameAr: `KPROOF-RV قسم RV2 تنبيه` }, [204]);
  let poison;

  await s.proof(1, 'X-H1 an unresolvable outbox row is recorded as failed (attempts, error) and later events still deliver', async () => {
    poison = sql1(`insert into shared.outbox_messages (id, type, content, occurred_utc, attempts)
      values (gen_random_uuid(), '${POISON_TYPE}', '{}', now() - interval '1 hour', 0) returning id`);
    log(`  poison row ${poison} (oldest pending: occurred one hour ago)`);
    // A real event after it: creating an employee publishes EmployeeHired (zero consumers - processed on the first pass).
    // HR-REDESIGN: was an approved leave (LeaveApproved), removed with the leave feature.
    const emp = await newEmployee(admin, 'rv2event');
    const deadline = Date.now() + 90000;
    let processed = '';
    while (Date.now() < deadline && !processed) {
      processed = sql1(`select processed_utc from shared.outbox_messages where content::text like '%${emp.id}%' and type like '%EmployeeHired%' and processed_utc is not null`);
      if (!processed) { await nudge(); await sleep(2000); }
    }
    ok(processed, 'the later EmployeeHired event was processed (the poison row no longer blocks the sweep)');
    const [attempts, error, next] = sql1(`select attempts, error, next_attempt_utc from shared.outbox_messages where id='${poison}'`).split(' | ');
    ok(Number(attempts) >= 1, `poison attempts ${attempts}`);
    ok(error && error.includes('Unresolvable outbox event type'), `poison error «${error}»`);
    ok(next, 'poison has a next attempt time');
    eq(sql1(`select processed_utc is null from shared.outbox_messages where id='${poison}'`), 't', 'poison still unprocessed (retry forever)');
  });

  await s.proof(2, 'X-M1 the backoff grows: the next attempt is ≥ 10 s after the previous one\'s, never retried before it', async () => {
    if (!poison) fail('needs proof 1');
    const read = () => sql1(`select attempts, extract(epoch from next_attempt_utc), extract(epoch from now()) from shared.outbox_messages where id='${poison}'`).split(' | ').map(Number);
    const [a1, n1] = read();
    // Nudge before the next attempt is due: no retry may happen early.
    await nudge();
    const [aEarly, , nowEarly] = read();
    if (nowEarly < n1) eq(aEarly, a1, 'no retry before next_attempt_utc');
    const deadline = Date.now() + 120000;
    let a2 = a1;
    let n2 = n1;
    while (Date.now() < deadline && a2 === a1) {
      await sleep(2000);
      await nudge();
      [a2, n2] = read();
    }
    eq(a2, a1 + 1, 'one more attempt after the backoff');
    const gap = n2 - n1;
    log(`  attempts ${a1} -> ${a2}; next_attempt gap ${gap.toFixed(1)} s (backoff after attempt ${a2}: ${5 * 2 ** Math.min(a2 - 1, 8)} s)`);
    ok(gap >= 5 * 2 ** Math.min(a2 - 1, 8) - 0.5, `gap ${gap} grew to at least the next backoff`);
  });

  // N2: the poison row is marked handled the way an operator would - processed now, the error kept, never deleted.
  if (poison) {
    sql(`update shared.outbox_messages set processed_utc = now() where id='${poison}'`);
    log(`  poison ${poison}: processed_utc set by hand (operator procedure), error kept: ${sql1(`select error is not null from shared.outbox_messages where id='${poison}'`)}`);
  }

  await s.proof(3, 'X-M3 switching the preferred supplier leaves an audit row for the cleared link', async () => {
    const product = await f.product('RV2 مفضّل');
    const link1 = (await api('POST', '/api/supplier-products', admin, { supplierId: f.ids.vendor, productId: product, supplierSku: null, lastKnownUnitValue: null, notes: 'KPROOF RV2' }, [201])).id;
    const link2 = (await api('POST', '/api/supplier-products', admin, { supplierId: f.ids.donor, productId: product, supplierSku: null, lastKnownUnitValue: null, notes: 'KPROOF RV2' }, [201])).id;
    await api('PUT', `/api/supplier-products/${link1}/preferred`, admin, undefined, [204]);
    await api('PUT', `/api/supplier-products/${link2}/preferred`, admin, undefined, [204]);
    eq(sql(`select "Id"::text || ':' || "IsPreferred" from sup."SupplierProducts" where "ProductId"='${product}' order by "Id"`), [`${link1}:false`, `${link2}:true`].sort().join('\n'), 'only link2 preferred');
    const audit = sql1(`select count(*) from shared.audit_logs where entity_name='SupplierProduct' and entity_id='${link1}' and changed_columns::text like '%IsPreferred%' and new_values::text like '%false%'`);
    ok(Number(audit) >= 1, `audit rows for the cleared link: ${audit}`);
  });

  await s.proof(4, 'X-L1 a proof whose bytes don\'t match its extension gets 400; a real PNG uploads', async () => {
    const P = await f.product('RV2 proof');
    const draft = (await f.familyIssue(f.ids.beneficiary, [[P, 1]], { submit: false })).id;
    const fake = await uploadProof(admin, draft, 'invoice.pdf', new TextEncoder().encode('MZ this is not a pdf'));
    eq(fake.status, 400, 'fake pdf status');
    eq(fake.data?.title, 'StockEntry.AttachmentContentMismatch', 'fake pdf code');
    eq(sql1(`select count(*) from inv."Attachments" where "OwnerId"='${draft}'`), 0, 'no metadata row for the fake');
    const real = await uploadProof(admin, draft, 'photo.png', PNG);
    eq(real.status, 200, 'real png status');
    eq(sql1(`select "ContentType" from inv."Attachments" where "OwnerId"='${draft}' and "IsActive"`), 'image/png', 'content type set by the server');
  });

  await s.proof(5, 'X-L8 /health is liveness, /health/ready checks the database', async () => {
    eq((await request('GET', '/health')).status, 200, '/health');
    const ready = await request('GET', '/health/ready');
    eq(ready.status, 200, '/health/ready');
  });

  await s.proof(6, 'X-M4 login and refresh limits are separate: login exhausted (429), refresh still 200; login works again after the window', async () => {
    const user = roleUser('Storekeeper');
    await userToken(admin, user); // makes sure the kproof password is set
    const res = await fetch(API_URL + '/api/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ userNameOrEmail: user.userName, password: await kproofPasswordForProof() }) });
    const session = { status: res.status, setCookie: res.headers.getSetCookie() };
    if (session.status !== 200) fail(`login for a refresh token -> ${session.status}`);
    // SEC-3: the refresh token is the ams_rt cookie, not a body field.
    const cookie = (session.setCookie ?? []).find((c) => c.startsWith('ams_rt='))?.split(';')[0];
    if (!cookie) fail('login set no ams_rt cookie');
    let status = 0;
    let tries = 0;
    while (status !== 429 && tries < 15) {
      status = await rawPost('/api/auth/login', { userNameOrEmail: `kproof.rv2.nobody.${tries}`, password: tempPassword() });
      tries++;
    }
    eq(status, 429, `login after ${tries} tries`);
    const refreshed = (await fetch(API_URL + '/api/auth/refresh', { method: 'POST', headers: { Cookie: cookie } })).status;
    eq(refreshed, 200, 'refresh while login is exhausted');
    log('  waiting 61 s for the login window to reset (N3)');
    await sleep(61000);
    const after = await rawPost('/api/auth/login', { userNameOrEmail: `kproof.rv2.nobody.after`, password: tempPassword() });
    eq(after, 401, 'login answers again (401 for an unknown user, not 429)');
  });

  return s.results;
}

// The kproof password (memory only): the same source lib.mjs uses - the AMS_SEED_ADMIN_PASSWORD user-secret locally,
// AMS_TEST_PASSWORD in the cloud.
async function kproofPasswordForProof() {
  if (MODE === 'CLOUD') return process.env.AMS_TEST_PASSWORD;
  const { execFileSync } = await import('node:child_process');
  const { join } = await import('node:path');
  const { REPO } = await import('./lib.mjs');
  const out = execFileSync('dotnet', ['user-secrets', 'list', '--json', '--project', join(REPO, 'src', 'Api')], { encoding: 'utf8' });
  return JSON.parse(out.slice(out.indexOf('{'), out.lastIndexOf('}') + 1)).AMS_SEED_ADMIN_PASSWORD;
}


