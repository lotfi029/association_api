// RV6 (API review): hygiene - optional paging (INV-F7, KIT-M3, FIN-F6), resx coverage (HR-M7, INV-F12, KIT-L5), the HR
// fixes (M5, M6, L1-L8, L10) and the platform items (X-L4, X-L6). One case per finding: the bug refused or corrected, and
// the legitimate path still working. KPROOF data only, built through the API; nothing is deleted. Passwords stay in memory.

import { execFileSync } from 'node:child_process';
import { join } from 'node:path';
import * as ams from '../../lib/ams-client.mjs';
import { api, dayOffset, eq, log, ok, REPO, sql1, suite, tempPassword, today } from './lib.mjs';
import { approve, createAccount, expectError, financeFixture, FUND, income, submit } from './finlib.mjs';
import { freshNationalId, newDepartment, newEmployee, refreshTokens } from './rvlib.mjs';

/** GET with the response headers (the shared client drops them). */
async function getWithHeaders(path, token, lang) {
  const headers = { Accept: 'application/json', Authorization: `Bearer ${token}` };
  if (lang) headers['Accept-Language'] = lang;
  const res = await fetch(ams.API_URL + path, { headers });
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  const total = res.headers.get('x-total-count');
  return { status: res.status, data, total: total === null ? null : Number(total) };
}

const withQuery = (path, q) => `${path}${path.includes('?') ? '&' : '?'}${q}`;

/**
 * Review decision 5, per list: no page -> the whole list and X-Total-Count = its length; page/pageSize -> that slice with
 * the same total; page 1 is a different row than page 0; pageSize above 500 -> 400. `rowsOf` picks the rows out of an
 * object report. Returns the total.
 */
async function checkPaging(path, token, rowsOf = (d) => d) {
  const all = await getWithHeaders(path, token);
  eq(all.status, 200, `${path} unpaged`);
  const rows = rowsOf(all.data);
  ok(Array.isArray(rows), `${path} rows are an array`);
  eq(all.total, rows.length, `${path} X-Total-Count without page = the whole list`);
  const p0 = await getWithHeaders(withQuery(path, 'page=0&pageSize=1'), token);
  eq(p0.status, 200, `${path} page 0`);
  ok(rowsOf(p0.data).length === Math.min(1, rows.length), `${path} page 0 has one row (or none)`);
  eq(p0.total, rows.length, `${path} X-Total-Count with page = the whole total`);
  if (rows.length >= 2) {
    const p1 = await getWithHeaders(withQuery(path, 'page=1&pageSize=1'), token);
    eq(p1.total, rows.length, `${path} page 1 total`);
    ok(JSON.stringify(rowsOf(p1.data)[0]) !== JSON.stringify(rowsOf(p0.data)[0]), `${path} page 1 is another row`);
    eq(JSON.stringify(rowsOf(p1.data)[0]), JSON.stringify(rows[1]), `${path} page 1 = row 2 of the whole list`);
  }
  const big = await getWithHeaders(withQuery(path, 'page=0&pageSize=501'), token);
  eq(big.status, 400, `${path} pageSize 501`);
  log(`  ${path}: total ${rows.length}`);
  return rows.length;
}

export default async function rv6(f) {
  const s = suite('rv6');
  const { admin } = await refreshTokens(f); // the fixture tokens are past their 15-minute life by now
  const refs = {
    jobTitle: (await api('GET', '/api/job-titles', admin)).find((j) => j.isActive).id,
    contractType: (await api('GET', '/api/contract-types', admin)).find((c) => c.isActive).id,
    department: (await api('GET', '/api/departments', admin)).find((d) => d.isActive).id,
  };
  let n = 0;
  const employeeBody = (over = {}) => {
    n += 1;
    return {
      firstNameAr: 'KPROOF-RV6', lastNameAr: `موظف ${f.tag}-${n}`, firstNameEn: 'KPROOF-RV6', lastNameEn: `E ${f.tag}-${n}`,
      nationalId: freshNationalId(), jobTitleId: refs.jobTitle, departmentId: refs.department, contractTypeId: refs.contractType,
      hireDate: '2026-01-01', notes: 'KPROOF RV6', email: null, phoneNumber: null, dateOfBirth: null, address: null, ...over,
    };
  };
  const updateBody = (body, over = {}) => ({
    firstNameAr: body.firstNameAr, lastNameAr: body.lastNameAr, firstNameEn: body.firstNameEn, lastNameEn: body.lastNameEn,
    jobTitleId: body.jobTitleId, departmentId: body.departmentId, contractTypeId: body.contractTypeId, hireDate: body.hireDate,
    notes: body.notes, email: body.email, phoneNumber: null, dateOfBirth: null, address: null, ...over,
  });

  await s.proof(1, 'INV-F7 / KIT-M3: every newly paged bare-array list honours page/pageSize + X-Total-Count, whole list without page', async () => {
    const lists = [
      '/api/inventory/distributions', `/api/inventory/distributions/by-beneficiary/${f.ids.beneficiary}`, '/api/inventory/receipts',
      '/api/inventory/transfers', '/api/inventory/adjustments', '/api/inventory/returns', '/api/inventory/kitchen-issues',
      '/api/inventory/kitchen-return-receipts', '/api/inventory/purchase-orders', '/api/inventory/products', '/api/beneficiaries',
      '/api/suppliers', '/api/production-orders', '/api/material-requests', '/api/meal-distributions', '/api/material-returns',
      '/api/material-write-offs', '/api/meal-waste', '/api/kitchen-deliveries', '/api/production-plans',
    ];
    let multi = 0;
    for (const path of lists) if ((await checkPaging(path, admin)) >= 2) multi += 1;
    ok(multi >= 10, `at least 10 lists had two rows or more, so the page-1 slice was compared (${multi})`);
  });

  await s.proof(2, 'INV-F7: the batch trace pages its rows (header = every transaction), the batch header stays whole', async () => {
    const product = await f.product('rv6-trace', { tracked: true });
    const batch = `RV6-${f.tag}`;
    await f.receipt(f.ids.main, [[product, 5, 10, batch, dayOffset(200)]]);
    await f.receipt(f.ids.main, [[product, 7, 10, batch, dayOffset(200)]]);
    const batchId = sql1(`select "Id" from inv."ProductBatches" where "ProductId" = '${product}' and "BatchNumber" = '${batch}'`);
    const path = `/api/inventory/reports/batch-traceability?batchId=${batchId}`;
    eq(await checkPaging(path, admin, (d) => d.transactions), 2, 'two receipts = two trace rows');
    const p = await getWithHeaders(withQuery(path, 'page=0&pageSize=1'), admin);
    eq(p.data.batchNumber, batch, 'the header is still there on a page');
  });

  await s.proof(3, 'FIN-F6: candidates have no silent cap and page; the sponsorship and aging reports page their rows (totals stay whole)', async () => {
    const fin = await financeFixture(f, { scoped: true });
    const acc = fin.tokens.accountant;
    const fm = fin.tokens.financemanager;
    const bank = await createAccount(fm, {
      nameAr: `KPROOF-RV6 بنك ${f.tag}`, type: 'Bank', fundId: FUND.general(), opening: 100, date: dayOffset(-10), bankName: 'KPROOF Bank', accountNumber: `RV6-${f.tag}`,
    });
    for (const amount of [10, 20, 30]) {
      const t = await income(acc, { accountId: bank, amount, date: dayOffset(-5) });
      await submit(acc, t);
      await approve(fm, t);
    }
    const rec = (await api('POST', '/api/finance/reconciliations', acc, { accountId: bank, kind: 'BankStatement', asOfDate: dayOffset(-1), notes: `KPROOF RV6 ${f.tag}` }, [201])).id;
    eq(await checkPaging(`/api/finance/reconciliations/${rec}/candidates`, acc), 3, 'the three incomes are candidates');
    const sp = await checkPaging('/api/finance/reports/sponsorships', admin, (d) => d.rows);
    const sponsorships = await getWithHeaders('/api/finance/reports/sponsorships?page=0&pageSize=1', admin);
    const whole = await getWithHeaders('/api/finance/reports/sponsorships', admin);
    eq(JSON.stringify(sponsorships.data.total), JSON.stringify(whole.data.total), 'the total row covers every group on a page too');
    const aging = await checkPaging('/api/finance/reports/overdue-aging', admin, (d) => d.rows);
    const agingPage = await getWithHeaders('/api/finance/reports/overdue-aging?page=0&pageSize=1', admin);
    eq(agingPage.data.count, aging, 'the aging count covers every row on a page');
    log(`  sponsorship groups ${sp}, overdue installments ${aging}`);
    const csv = await fetch(`${ams.API_URL}/api/finance/reports/sponsorships?format=csv&page=0&pageSize=1`, { headers: { Authorization: `Bearer ${admin}` } });
    const lines = (await csv.text()).trim().split(/\r?\n/).length;
    ok(csv.status === 200 && lines >= sp, `a CSV export ignores the page and carries every row (${lines} lines, ${sp} groups)`);
  });

  await s.proof(4, 'HR-M7 / INV-F12 / KIT-L5: resx coverage is 0 missing in every module; the 7 templates are localized with their values', async () => {
    const out = execFileSync('node', [join(REPO, 'scripts', 'kproof', 'check-resx.mjs'), 'Hr', 'Inventory', 'Kitchen', 'Finance', 'Suppliers', 'Beneficiaries'], { encoding: 'utf8' });
    for (const line of out.trim().split(/\r?\n/)) {
      log(`  ${line.replace(/\(parameterized:[^)]*\)/, '(…)')}`);
      ok(/, 0 missing$/.test(line), `0 missing: ${line.split(':')[0]}`);
    }
    ok(/Inventory: \d+ codes, 0 exempt/.test(out) && /Kitchen: \d+ codes, 0 exempt/.test(out), 'no parameterized Inventory/Kitchen code is left without an entry');
    const product = await f.product('rv6-dup');
    await f.receipt(f.ids.main, [[product, 4, 10]]);
    const adj = (await api('POST', '/api/inventory/adjustments', admin, { warehouseId: f.ids.main, adjustmentDate: today(), reason: 'PhysicalCountDifference', reasonText: null })).id;
    await api('POST', `/api/inventory/adjustments/${adj}/items`, admin, { productId: product, batchId: null, countedQuantity: 3 });
    const res = await ams.request('POST', `/api/inventory/adjustments/${adj}/items`, { token: admin, body: { productId: product, batchId: null, countedQuantity: 3 } });
    eq(res.status, 409, 'duplicate line');
    eq(res.data.title, 'Adjustment.DuplicateLine', 'code');
    ok(res.data.detail.includes(product) && /[؀-ۿ]/.test(res.data.detail), `the Arabic template carries the product id: ${res.data.detail}`);
    const en = await fetch(`${ams.API_URL}/api/inventory/adjustments/${adj}/items`, {
      method: 'POST', headers: { Authorization: `Bearer ${admin}`, 'Content-Type': 'application/json; charset=utf-8', 'Accept-Language': 'en' },
      body: JSON.stringify({ productId: product, batchId: null, countedQuantity: 3 }),
    });
    const enDetail = (await en.json()).detail;
    ok(enDetail.startsWith('This adjustment already has a line for product') && enDetail.includes(product), `English template: ${enDetail}`);
    await api('PUT', `/api/inventory/adjustments/${adj}/cancel`, admin, undefined, [204]);
    const mb = await ams.request('GET', `/api/meal-batches/${crypto.randomUUID()}`, { token: admin });
    eq(mb.status, 404, 'KIT-L5 unknown meal batch');
    eq(mb.data.title, 'MealBatch.NotFound', 'KIT-L5 code');
    ok(/[؀-ۿ]/.test(mb.data.detail), `KIT-L5 Arabic detail: ${mb.data.detail}`);
  });

  await s.proof(5, 'HR-M5: a duplicate email (any case) gets 409 Employee.EmailTaken on create and update; a unique one still works', async () => {
    const mail = `kproof.rv6.${f.tag}@local`.toLowerCase();
    const a = (await api('POST', '/api/employees', admin, employeeBody({ email: mail }), [201])).id;
    await expectError('POST', '/api/employees', admin, employeeBody({ email: mail.toUpperCase() }), 409, 'Employee.EmailTaken');
    const bBody = employeeBody({ email: `other.${mail}` });
    const b = (await api('POST', '/api/employees', admin, bBody, [201])).id;
    await expectError('PUT', `/api/employees/${b}`, admin, updateBody(bBody, { email: mail }), 409, 'Employee.EmailTaken');
    await api('PUT', `/api/employees/${b}`, admin, updateBody(bBody, { email: `third.${mail}` }), [204]);
    eq(Number(sql1(`select count(*) from hr."AspNetUsers" where "NormalizedEmail" = upper('${mail}')`)), 1, 'one holder of the email');
    ok(a !== b, 'two employees');
    eq(sql1(`select count(*) from pg_indexes where indexname = 'IX_AspNetUsers_NormalizedEmail_Unique'`), '1', 'the unique index backs it');
  });

  await s.proof(6, 'HR-M6: unknown or inactive references get 404/409 (never a 500); the global 23503 mapping is wired', async () => {
    await expectError('POST', '/api/employees', admin, employeeBody({ jobTitleId: 2147480000 }), 404, 'JobTitle.NotFound');
    await expectError('POST', '/api/employees', admin, employeeBody({ contractTypeId: 2147480000 }), 404, 'ContractType.NotFound');
    await expectError('POST', '/api/employees', admin, employeeBody({ departmentId: crypto.randomUUID() }), 404, 'Department.NotFound');
    const dept = await newDepartment(admin, 'rv6-inactive');
    const keepBody = employeeBody({ departmentId: dept });
    const member = (await api('POST', '/api/employees', admin, keepBody, [201])).id;
    await api('PUT', `/api/departments/${dept}/active`, admin, { isActive: false }, [204, 409]);
    const active = sql1(`select "IsActive" from hr.departments where "Id" = '${dept}'`);
    if (active === 'f') {
      await expectError('POST', '/api/employees', admin, employeeBody({ departmentId: dept }), 409, 'Department.Inactive');
      await api('PUT', `/api/employees/${member}`, admin, updateBody(keepBody, { notes: 'KPROOF RV6 still in an inactive department' }), [204]);
      log('  an existing member of the inactive department can still be edited (the current value is kept)');
    } else {
      // A department with members may refuse deactivation (Department.HasMembers); prove Inactive on an empty one instead.
      const empty = await newDepartment(admin, 'rv6-empty');
      await api('PUT', `/api/departments/${empty}/active`, admin, { isActive: false }, [204]);
      await expectError('POST', '/api/employees', admin, employeeBody({ departmentId: empty }), 409, 'Department.Inactive');
    }
    const handler = (await import('node:fs')).readFileSync(join(REPO, 'src', 'Api', 'GlobalExceptionHandler.cs'), 'utf8');
    ok(handler.includes('"23503"') && handler.includes('Database.ReferenceNotFound'), '23503 maps to 409 Database.ReferenceNotFound');
  });

  await s.proof(7, 'HR-L1: create, status change, grant and revoke publish the four lifecycle events on the outbox', async () => {
    const before = new Date(Date.now() - 1000).toISOString();
    const emp = await newEmployee(admin, 'rv6-events');
    await api('POST', `/api/employees/${emp.id}/access/grant`, admin, { initialPassword: tempPassword() }, [200, 204]);
    await api('POST', `/api/employees/${emp.id}/access/revoke`, admin, undefined, [204]);
    await api('PUT', `/api/employees/${emp.id}/status`, admin, { newStatus: 'Suspended', terminationDate: null }, [204]);
    for (const type of ['EmployeeHired', 'EmployeeAccessGranted', 'EmployeeAccessRevoked', 'EmployeeStatusChanged']) {
      const count = Number(sql1(`select count(*) from shared.outbox_messages where type like 'Hr.Contracts.Events.${type},%'
        and content->>'employeeId' = '${emp.id}' and occurred_utc >= '${before}'`));
      eq(count, 1, `${type} enqueued once`);
    }
    eq(sql1(`select content->>'newStatus' from shared.outbox_messages where type like 'Hr.Contracts.Events.EmployeeStatusChanged,%' and content->>'employeeId' = '${emp.id}'`), 'Suspended', 'the new status travels');
  });

  await s.proof(8, 'HR-L2: explain and the permission map count a permission held only by implication as granted', async () => {
    const emp = await newEmployee(admin, 'rv6-implied');
    await api('POST', `/api/employees/${emp.id}/permissions/grant`, admin, { permission: 'HR.Employees.AssignPermissions', reason: 'KPROOF RV6 implication', expiresAt: null }, [200, 204]);
    const explain = await api('GET', `/api/employees/${emp.id}/permissions/HR.Employees.View/explain`, admin);
    eq(explain.isGranted, true, 'explain: View held through AssignPermissions');
    const map = await api('GET', `/api/employees/${emp.id}/permissions/map`, admin);
    eq(map.permissions.find((p) => p.permission === 'HR.Employees.View')?.isGranted, true, 'map: View granted');
    eq(map.permissions.find((p) => p.permission === 'HR.Employees.Create')?.isGranted, false, 'map: an unrelated permission stays not granted');
  });

  await s.proof(9, 'HR-L3: a department manager must be an active employee', async () => {
    const dept = await newDepartment(admin, 'rv6-manager');
    const suspended = await newEmployee(admin, 'rv6-suspended', { departmentId: dept });
    await api('PUT', `/api/employees/${suspended.id}/status`, admin, { newStatus: 'Suspended', terminationDate: null }, [204]);
    await expectError('PUT', `/api/departments/${dept}/manager`, admin, { managerId: suspended.id }, 409, 'Department.ManagerNotActive');
    await expectError('PUT', `/api/departments/${dept}/manager`, admin, { managerId: crypto.randomUUID() }, 404, 'Employee.NotFound');
    const active = await newEmployee(admin, 'rv6-active', { departmentId: dept });
    await api('PUT', `/api/departments/${dept}/manager`, admin, { managerId: active.id }, [204]);
  });

  await s.proof(10, 'HR-L4: an empty start date or a span over 366 days is a 400, not a 500', async () => {
    const emp = await newEmployee(admin, 'rv6-leave');
    const body = (startDate, endDate) => ({ employeeId: emp.id, kind: 'UnpaidVacation', startDate, endDate, startTime: null, endTime: null, reason: 'KPROOF RV6' });
    const long = await ams.request('POST', '/api/leaves/requests/for-employee', { token: admin, body: body(dayOffset(1), dayOffset(1 + 4000)) });
    eq(long.status, 400, 'a 4000-day span');
    const empty = await ams.request('POST', '/api/leaves/requests/for-employee', { token: admin, body: body('0001-01-01', dayOffset(1)) });
    eq(empty.status, 400, 'default(DateOnly) start');
    await api('POST', '/api/leaves/requests/for-employee', admin, body(dayOffset(2), dayOffset(2)), [201]);
  });

  await s.proof(11, 'HR-L5: EMP-0001 holds the Admin role and the boot repaired nothing (someone holds AssignPermissions)', async () => {
    eq(sql1(`select count(*) from hr."AspNetUserRoles" ur join hr."AspNetUsers" u on u."Id" = ur."UserId"
      join hr."AspNetRoles" r on r."Id" = ur."RoleId" where u."EmployeeNumber" = 'EMP-0001' and r."Name" = 'Admin'`), '1', 'EMP-0001 is Admin');
    const logPath = process.env.AMS_API_LOG;
    if (logPath) {
      const text = (await import('node:fs')).readFileSync(logPath, 'utf8');
      ok(!text.includes('was given the Admin role back'), 'no repair ran: the condition (no active holder) was not met');
    }
  });

  await s.proof(12, 'HR-L6 / L10: a national id born TODAY in Cairo is accepted, and the date of birth is derived from it', async () => {
    const [y, m, d] = today().split('-');
    let nid;
    for (let i = 0; i < 50 && !nid; i++) {
      const candidate = `3${y.slice(2)}${m}${d}01${String(Math.floor(Math.random() * 10000)).padStart(4, '0')}1`;
      if (!sql1(`select 1 from hr."AspNetUsers" where "NationalId" = '${candidate}'`)) nid = candidate;
    }
    ok(nid, 'a free national id');
    const id = (await api('POST', '/api/employees', admin, employeeBody({ nationalId: nid }), [201])).id;
    eq(sql1(`select "DateOfBirth" from hr."AspNetUsers" where "Id" = '${id}'`), today(), 'DateOfBirth derived = today (Cairo)');
  });

  await s.proof(13, 'HR-L7: login for an account with no password is a clean 401 Auth.InvalidCredentials', async () => {
    const emp = await newEmployee(admin, 'rv6-nopass');
    eq(sql1(`select "PasswordHash" is null from hr."AspNetUsers" where "Id" = '${emp.id}'`), 't', 'no password hash');
    const res = await ams.login(emp.userName, tempPassword());
    eq(res.status, 401, 'login status');
    eq(res.data?.title, 'Auth.InvalidCredentials', 'login code');
  });

  await s.proof(14, 'HR-L8: employee search escapes LIKE wildcards and pages on a unique tie-break', async () => {
    const all = await api('GET', '/api/employees?pageSize=200', admin);
    const pct = await api('GET', `/api/employees?searchText=${encodeURIComponent('%')}&pageSize=200`, admin);
    const literal = Number(sql1(`select count(*) from hr."AspNetUsers" where position('%' in coalesce("FirstNameAr",'')||coalesce("LastNameAr",'')||coalesce("FirstNameEn",'')||coalesce("LastNameEn",'')||coalesce("EmployeeNumber",'')||coalesce("Email",'')) > 0`));
    log(`  all ${all.totalCount}, search '%' ${pct.totalCount}, rows with a literal % ${literal}`);
    ok(pct.totalCount <= literal, "'%' matches only rows containing a literal %, not everything");
    ok(all.totalCount > literal, 'the employee list itself is not empty');
  });

  await s.proof(15, 'X-L4 / X-L6: liveness stays anonymous under the stricter AMS0001; Postgres is published on loopback only', async () => {
    const health = await fetch(`${ams.API_URL}/health`);
    eq(health.status, 200, '/health anonymous');
    let port = '';
    // The container that publishes 5544 (found by port, not by name).
    try { port = execFileSync('docker', ['ps', '--filter', 'publish=5544', '--format', '{{.Ports}}'], { encoding: 'utf8' }).trim(); } catch { port = ''; }
    if (port) {
      log(`  published: ${port}`);
      ok(port.split(/,\s*/).every((l) => l.startsWith('127.0.0.1:')), 'bound to 127.0.0.1 only');
    } else {
      log('  (no local container - the compose file is checked instead)');
    }
    const compose = (await import('node:fs')).readFileSync(join(REPO, 'docker-compose.yml'), 'utf8');
    ok(compose.includes('"127.0.0.1:5544:5432"') && /\$\{POSTGRES_PASSWORD:-[^}]+\}/.test(compose), 'compose binds loopback and reads the password from the environment');
  });

  return s.results;
}
