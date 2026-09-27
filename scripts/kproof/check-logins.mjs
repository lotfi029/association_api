// Linux cloud container only. Not for local Windows.
//
// CLOUD-0A exit check: every kproof.<role>@local logs in with AMS_TEST_PASSWORD (200, no pending
// change), and the permission catalog (as admin) has exactly the expected number of entries.
// Usage: node check-logins.mjs <expectedCatalogCount>. Exits 1 on the first failure.

import { call, fail, log, login, loginAdmin, readKproof, requireEnv, run } from '../lib/ams-client.mjs';

run(async () => {
  const expected = Number.parseInt(process.argv[2] ?? '', 10);
  if (!Number.isFinite(expected)) fail('usage: check-logins.mjs <expectedCatalogCount>');
  const test = requireEnv('AMS_TEST_PASSWORD');

  for (const user of readKproof('users.json').users) {
    const res = await login(user.email, test);
    if (res.status !== 200 || res.data.mustChangePassword) fail(`login ${user.email} -> ${res.status}`);
    log(`login ${user.email} -> 200`);
  }

  const admin = await loginAdmin();
  const catalog = await call('GET', '/api/permissions/catalog', { token: admin });
  log(`catalog count = ${catalog.length} (expected ${expected})`);
  if (catalog.length !== expected) fail(`catalog count ${catalog.length} != ${expected}`);
});
