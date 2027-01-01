// The notification center (association_docs#292), ticket 303: employees, my password and my drafts: 34 to 40.
// A proof makes the matter as a user would, waits for the check and reads the list as each person. Shared helpers: ntflib.mjs.
//   1  34: a locked account reaches HR, the manager of the person's department who may open it, and «مدير النظام»; nobody else
//   2  34: «تم» when it is opened, and when the lock ends by itself; a wrong password that locks nothing tells nobody
//   3  35: a sign-in with no role, the day after it was given and not before; «تم» when a role is given
//   4  36: a temporary password nobody changed for 3 days; «تم» when its owner changes it, and told anew after another reset
//   5  37: an exception that ends within the days of the employees page, also for the manager of the department the person moves to; 40: the copy of the employee concerned, which only informs
//   6  38: my own password, by the age the password policy allows; «تم» when I change it; nobody else hears of it
//      a password that ended waits until it is changed, also after the sign-in that asks for another; HR is not told of it (36)
//   7  34 to 37 say how many: two, five, eleven
//   8  39: my own drafts of the eight kinds of «أكمل ما بدأته», after three days and not before; mine alone, «مدير النظام» too
//   9  39: only what I may still finish
//   10 39 says how many: two, five, eleven
import { API_URL } from '../../lib/ams-client.mjs';
import { categoryId, createAccount, fundOf } from './finlib.mjs';
import { api, dayOffset, eq, kproofPassword, login, ok, sql, suite, tempPassword, today, userToken, waitFor } from './lib.mjs';
import { borrower, product, registerLoan, setup } from './loanlib.mjs';
import { check, list, mine, morning, one, said } from './ntflib.mjs';
import { employeeNames, giveRole, newDepartment, newEmployee, newUser, setManager } from './rvlib.mjs';

const [LOCKED, NO_ROLE, TEMPORARY, EXCEPTION, MY_PASSWORD, DRAFTS, MY_EXCEPTION] = [34, 35, 36, 37, 38, 39, 40];

employeeNames({
  ntfempofficer: 'مسؤول الموظفين', ntfempmanager: 'مدير القسم', ntfempother: 'مدير قسم آخر', ntfempviewer: 'مدير يعرض فقط', ntfempkeeper: 'أمين مخزن بلا موظفين',
  ntfemplocked: 'المقفل حسابه', ntfemptyping: 'أخطأ في كلمة المرور', ntfempnorole: 'له دخول بلا دور', ntfemphasrole: 'له دور', ntfempfresh: 'دخوله اليوم',
  ntfemptemp: 'كلمته مؤقتة', ntfempexcept: 'له استثناء', ntfemppass: 'كلمته تنتهي', ntfempcrowd: 'واحد من كثيرين',
  ntfempmaker: 'صاحب المسودات', ntfempcolleague: 'زميل له مسودة', ntfempstopped: 'لم يعد يطلب', ntfempmany: 'له مسودات كثيرة',
});

// Sign-ins from addresses of their own, as in sec3: they never use up the suite's 10 a minute.
let ipSeq = 0;
const signIn = (person, password) => fetch(`${API_URL}/api/auth/login`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json; charset=utf-8', 'X-Forwarded-For': `198.51.100.${1 + (ipSeq++ % 120)}` },
  body: JSON.stringify({ userNameOrEmail: person.userName, password }),
});
const wrongPasswords = async (person, times) => {
  for (let i = 0; i < times; i += 1) eq((await signIn(person, 'KPROOF-wrong')).status, 401, 'a wrong password');
};
const ids = (people) => people.map((p) => `'${p.id}'`).join(', ');
/** Five wrong passwords lock an account. */
const lock = (person) => wrongPasswords(person, 5);

export default async function ntfemp(f) {
  const s = suite('ntfemp', { sameDay: true });
  const { admin } = f.tokens;

  /** What a person's notification says of an employee: the name as the employees page shows it. */
  const nameOf = async (person) => {
    const { firstNameAr, lastNameAr } = await api('GET', `/api/employees/${person.id}`, admin);
    return `${firstNameAr} ${lastNameAr}`;
  };
  const grant = async (person, ...permissions) => {
    for (const permission of permissions) {
      await api('POST', `/api/employees/${person.id}/permissions/grant`, admin, { permission, reason: 'KPROOF', expiresAt: null }, [204]);
    }
    person.token = await userToken(admin, person);
  };
  /** Someone who manages a department of their own, with these permissions beside their role. */
  const departmentManager = async (label, ...permissions) => {
    const department = await newDepartment(admin, 'الإشعارات');
    const person = await newUser(admin, label, ['Manager']);
    await setManager(admin, department, person.id);
    if (permissions.length) await grant(person, ...permissions);
    return { ...person, department };
  };
  const about = async (reader, person, kind) => {
    const name = await nameOf(person);
    return (await mine(reader.token, kind)).filter((n) => n.lineAr === name);
  };

  await s.proof(1, 'A locked account reaches whoever may open it, inside their own departments', async () => {
    const officer = await newUser(admin, 'ntfempofficer', ['HR']);
    const manager = await departmentManager('ntfempmanager', 'HR.Employees.Unlock');
    const other = await departmentManager('ntfempother', 'HR.Employees.Unlock');
    const viewer = await newUser(admin, 'ntfempviewer', ['Manager']);
    const keeper = await newUser(admin, 'ntfempkeeper', ['Storekeeper']);
    const person = await newUser(admin, 'ntfemplocked', [], { departmentId: manager.department });
    await lock(person);
    await waitFor(async () => (await about(officer, person, LOCKED)).length > 0, 'the officer\'s notification', 30000);

    const [row] = await about(officer, person, LOCKED);
    eq(`${row.titleAr} | ${row.module} ${row.total} ${row.isUnread} ${row.isLate}`, 'حساب موظف بانتظار فك القفل | employees 1 true false', 'the text');
    eq(JSON.stringify((await one(officer.token, row.id)).records), JSON.stringify([{ recordId: person.id, nameAr: await nameOf(person) }]), 'it opens the employee');
    eq((await about(manager, person, LOCKED)).length, 1, 'the manager of their department');
    eq((await about({ token: admin }, person, LOCKED)).length, 1, 'مدير النظام');
    for (const [who, reader] of [['the manager of another department', other], ['a manager who may only look', viewer], ['a storekeeper', keeper]]) {
      eq((await list(reader.token)).items.length, 0, `${who}: nothing`);
    }
  });

  await s.proof(2, '«تم» when the account is opened, and when it opens by itself; locked again at once is told anew', async () => {
    const officer = await newUser(admin, 'ntfempofficer', ['HR']);
    const [opened, waited] = [await newUser(admin, 'ntfemplocked'), await newUser(admin, 'ntfemplocked')];
    const typing = await newUser(admin, 'ntfemptyping');
    await wrongPasswords(typing, 4);
    const row = async (person) => (await about(officer, person, LOCKED))[0];
    for (const person of [opened, waited]) { // one after the other: two that one check finds are one notification
      await lock(person);
      await waitFor(() => row(person), 'each', 30000);
    }
    eq((await about(officer, typing, LOCKED)).length, 0, 'four wrong passwords lock nothing');

    await api('POST', `/api/employees/${opened.id}/unlock`, admin, undefined, [200, 204]);
    await waitFor(async () => (await row(opened)).isDone, 'opened', 30000);
    eq((await row(waited)).isDone, false, 'the other still waits');
    sql(`update hr."AspNetUsers" set "LockoutEnd" = now() where "Id" = '${waited.id}'`); // its half hour is over
    await waitFor(async () => (await row(waited)).isDone, 'the lock ended', 30000);

    // Another lock is another matter, however soon (association_docs#313): a second notification, so a second push.
    await lock(opened);
    await waitFor(async () => (await about(officer, opened, LOCKED)).length === 2, 'the second lock is told', 30000);
    eq((await about(officer, opened, LOCKED)).map((n) => `${n.isDone} ${n.isUnread}`).sort().join(' / '), 'false true / true false', 'the second waits, unread; the first stays «تم»');
  });

  /** The database is told that sign-in was given to them, or their password set, some days ago. */
  const givenSignIn = (days, ...people) => sql(`update hr.password_history set "CreatedAt" = "CreatedAt" - interval '${days} days' where "UserId" in (${ids(people)})`);
  const passwordSet = (days, ...people) => sql(`update hr."AspNetUsers" set "PasswordChangedAt" = now() - interval '${days} days' where "Id" in (${ids(people)})`);
  /** Someone with a sign-in they never used. */
  const withSignIn = async (label, opts) => {
    const person = await newEmployee(admin, label, opts);
    await api('POST', `/api/employees/${person.id}/access/grant`, admin, { initialPassword: tempPassword() }, [200, 204]);
    return person;
  };
  const rowOf = async (reader, person, kind) => (await about(reader, person, kind))[0];
  /** The officer and the manager of the person's department are told, with this text; the other manager and the storekeeper are not. */
  const toldInside = async (kind, person, titleAr, { officer, manager, other, keeper }) => {
    for (const [who, reader] of [['the officer', officer], ['the manager', manager], ['مدير النظام', { token: admin }]]) {
      const row = await rowOf(reader, person, kind);
      eq(`${row?.titleAr} | ${row?.module} ${row?.isDone}`, `${titleAr} | employees false`, `${kind}: ${who}`);
    }
    for (const [who, reader] of [['the manager of another department', other], ['a storekeeper', keeper]]) {
      eq((await mine(reader.token, kind)).length, 0, `${kind}: ${who}`);
    }
  };
  const readers = async (permission) => ({
    officer: await newUser(admin, 'ntfempofficer', ['HR']),
    manager: await departmentManager('ntfempmanager', permission),
    other: await departmentManager('ntfempother', permission),
    keeper: await newUser(admin, 'ntfempkeeper', ['Storekeeper']),
  });

  await morning(NO_ROLE, TEMPORARY, EXCEPTION, MY_EXCEPTION, MY_PASSWORD, DRAFTS); // what earlier runs left is told before, not with ours

  await s.proof(3, 'A sign-in with no role is told the day after it was given', async () => {
    const all = await readers('HR.Employees.AssignRoles');
    const inside = { departmentId: all.manager.department };
    const person = await withSignIn('ntfempnorole', inside);
    const [fresh, hasRole] = [await withSignIn('ntfempfresh', inside), await newUser(admin, 'ntfemphasrole', ['Storekeeper'], inside)];
    givenSignIn(1, person, hasRole);
    await morning(NO_ROLE);
    await toldInside(NO_ROLE, person, 'حساب دخول بلا دور', all);
    eq(await rowOf(all.officer, fresh, NO_ROLE), undefined, 'given today');
    eq(await rowOf(all.officer, hasRole, NO_ROLE), undefined, 'has a role');

    const told = await rowOf(all.officer, person, NO_ROLE);
    eq((await one(all.officer.token, told.id)).records[0].recordId, person.id, 'it opens the employee');
    await userToken(admin, person); // they sign in and choose a password: still no role
    await check();
    eq((await rowOf(all.officer, person, NO_ROLE)).isDone, false, 'a new password gives no role');
    await giveRole(admin, person.id, 'Cook');
    await waitFor(async () => (await rowOf(all.officer, person, NO_ROLE)).isDone, 'a role is given', 30000);
  });

  await s.proof(4, 'A temporary password that nobody changed for three days', async () => {
    const all = await readers('HR.Employees.ResetPassword');
    const inside = { departmentId: all.manager.department };
    const person = await withSignIn('ntfemptemp', inside);
    const [fresh, changed] = [await withSignIn('ntfempfresh', inside), await newUser(admin, 'ntfemphasrole', ['Storekeeper'], inside)];
    passwordSet(3, person, changed);
    passwordSet(2, fresh);
    await morning(TEMPORARY);
    await toldInside(TEMPORARY, person, 'حساب دخول بكلمة مرور مؤقتة', all);
    eq(await rowOf(all.officer, fresh, TEMPORARY), undefined, 'two days');
    eq(await rowOf(all.officer, changed, TEMPORARY), undefined, 'their own password');

    await userToken(admin, person); // resets it, signs in and chooses their own
    await waitFor(async () => (await rowOf(all.officer, person, TEMPORARY)).isDone, 'they changed it', 30000);
    await api('POST', `/api/employees/${person.id}/password-reset`, admin, { newPassword: tempPassword() }, [200, 204]);
    passwordSet(4, person);
    await morning(TEMPORARY);
    eq((await about(all.officer, person, TEMPORARY)).map((n) => n.isDone).join(' '), 'false true', 'another reset is told anew');
  });

  const except = (person, permission, endsInDays, kind = 'grant') => api('POST', `/api/employees/${person.id}/permissions/${kind}`, admin,
    { permission, reason: 'KPROOF', expiresAt: new Date(Date.now() + endsInDays * 86400000).toISOString() }, [204]);

  await s.proof(5, 'An exception that ends within the days of the employees page, and the copy of whom it concerns', async () => {
    const all = await readers('HR.Employees.AssignPermissions');
    const inside = { departmentId: all.manager.department };
    const person = await newUser(admin, 'ntfempexcept', ['Storekeeper'], inside);
    const later = await newUser(admin, 'ntfempfresh', ['Storekeeper'], inside);
    await except(person, 'Inventory.PurchaseOrders.Manage', 5);
    await except(later, 'Inventory.PurchaseOrders.Manage', 20);
    for (const p of [person, later]) p.token = await userToken(admin, p); // an exception signs its employee out
    await morning(EXCEPTION, MY_EXCEPTION);
    await toldInside(EXCEPTION, person, 'قرب انتهاء استثناء صلاحية', all);
    eq(await rowOf(all.officer, later, EXCEPTION), undefined, 'ends in 20 days');

    // Moved to the other manager's department: told there in the next morning, for it came to them then; the first manager reads it no more.
    const moveTo = async (departmentId) => {
      const e = await api('GET', `/api/employees/${person.id}`, admin);
      await api('PUT', `/api/employees/${person.id}`, admin, {
        firstNameAr: e.firstNameAr, lastNameAr: e.lastNameAr, departmentId, hireDate: e.hireDate, notes: e.notes, email: e.email, phoneNumber: e.phoneNumber, dateOfBirth: e.dateOfBirth, address: e.address,
      }, [200, 204]);
    };
    await moveTo(all.other.department);
    await check();
    eq(`${await rowOf(all.manager, person, EXCEPTION)} ${await rowOf(all.other, person, EXCEPTION)}`, 'undefined undefined', 'moved: not the first manager\'s any more, and the other is told in the morning');
    await morning(EXCEPTION);
    eq((await rowOf(all.other, person, EXCEPTION))?.titleAr, 'قرب انتهاء استثناء صلاحية', 'the other manager');
    eq((await about(all.officer, person, EXCEPTION)).length, 1, 'the officer is not told again');

    const labelAr = (await api('GET', '/api/permissions/catalog', admin)).find((p) => p.permission === 'Inventory.PurchaseOrders.Manage').labelAr;
    const copies = async (reader) => (await list(reader.token)).items.filter((n) => n.kind === MY_EXCEPTION);
    const [copy, ...more] = await copies(person);
    eq(`${copy?.titleAr} | ${copy?.lineAr} | ${copy?.module} ${copy?.isUnread} ${more.length}`, `قرب انتهاء استثناء في صلاحياتك | ${labelAr} | me true 0`, 'their own copy');
    eq((await copies(later)).length + (await copies(all.officer)).length + (await copies(all.manager)).length, 0, 'nobody else has one');

    const told = await rowOf(all.officer, person, EXCEPTION);
    eq(JSON.stringify((await one(all.officer.token, told.id)).records), JSON.stringify([{ recordId: person.id, nameAr: await nameOf(person) }]), 'it opens the employee');
    await api('DELETE', `/api/employees/${person.id}/permissions/Inventory.PurchaseOrders.Manage`, admin, undefined, [200, 204]);
    await waitFor(async () => (await rowOf(all.officer, person, EXCEPTION)).isDone, 'the exception is taken back', 30000);
    person.token = await userToken(admin, person);
    eq((await copies(person)).map((n) => n.isDone).join(), 'false', 'a copy that informs is never «تم»');
  });

  await s.proof(6, 'My password ends soon: told to me alone', async () => {
    const officer = await newUser(admin, 'ntfempofficer', ['HR']);
    const [mineEnds, notYet] = [await newUser(admin, 'ntfemppass', ['Storekeeper']), await newUser(admin, 'ntfempfresh', ['Storekeeper'])];
    const age = (await api('GET', '/api/settings/password-policy', admin)).maxAgeDays;
    ok(age > 8, `passwords end (${age} days)`);
    passwordSet(age - 6, mineEnds); // six days left
    passwordSet(age - 9, notYet); // nine
    await morning(MY_PASSWORD);
    const [row, ...more] = await mine(mineEnds.token, MY_PASSWORD);
    eq(`${row?.titleAr} | ${row?.lineAr} | ${row?.module} ${row?.isDone} ${more.length}`, 'كلمة مرورك تنتهي خلال 7 أيام |  | me false 0', 'the text');
    eq((await one(mineEnds.token, row.id)).records.map((r) => r.nameAr).join(), '', 'it names nobody');
    for (const [who, reader] of [['nine days left', notYet], ['the officer', officer]]) eq((await mine(reader.token, MY_PASSWORD)).length, 0, who);

    /** They set their password that many days ago, as if it had always been. */
    const setAgo = (days, person) => {
      const at = `now() - interval '${days} days'`;
      sql(`update hr.password_history set "CreatedAt" = ${at} where "UserId" = '${person.id}';
           update hr."AspNetUsers" set "PasswordChangedAt" = ${at} where "Id" = '${person.id}';
           update ntf."Matters" set "Date" = ((${at}) at time zone 'Africa/Cairo')::date where "RecordId" = '${person.id}' and "Kind" = ${MY_PASSWORD} and "SolvedAtUtc" is null`);
    };
    setAgo(age + 1, mineEnds);
    await check();
    eq((await mine(mineEnds.token, MY_PASSWORD)).map((n) => `${n.id === row.id} ${n.isDone}`).join(), 'true false', 'it ended, and nobody changed it: it still waits');
    const { data } = await login(mineEnds.userName, kproofPassword());
    eq(data.mustChangePassword, true, 'the sign-in asks for another');
    sql(`update hr."AspNetUsers" set "PasswordChangedAt" = "PasswordChangedAt" - interval '3 days' where "Id" = '${mineEnds.id}'`); // three days since that sign-in
    await morning(MY_PASSWORD, TEMPORARY);
    eq((await about(officer, mineEnds, TEMPORARY)).length, 0, 'it is their own: nobody gave it to them, so HR is told nothing');

    const chosen = tempPassword();
    await api('POST', '/api/auth/change-password', data.accessToken, { currentPassword: kproofPassword(), newPassword: chosen }, [204]);
    const token = (await login(mineEnds.userName, chosen)).data.accessToken;
    await waitFor(async () => (await mine(token, MY_PASSWORD))[0]?.isDone, 'a new password', 30000);
    eq((await mine(token, MY_PASSWORD)).map((n) => n.id).join(), row.id, 'told once, from its first morning to its end');
  });

  await s.proof(7, '34, 35, 36 and 37 say how many', async () => {
    const texts = {
      2: ['حسابا موظفين بانتظار فك القفل', 'حسابا دخول بلا دور', 'حسابا دخول بكلمة مرور مؤقتة', 'قرب انتهاء استثناءي صلاحية'],
      5: ['5 حسابات موظفين بانتظار فك القفل', '5 حسابات دخول بلا دور', '5 حسابات دخول بكلمة مرور مؤقتة', 'قرب انتهاء 5 استثناءات صلاحية'],
      11: ['11 حساب موظف بانتظار فك القفل', '11 حساب دخول بلا دور', '11 حساب دخول بكلمة مرور مؤقتة', 'قرب انتهاء 11 استثناء صلاحية'],
    };
    const people = [];
    while (people.length < 18) people.push(await withSignIn('ntfempcrowd'));
    for (const person of people) await except(person, 'Inventory.PurchaseOrders.Manage', 60);
    const kinds = [NO_ROLE, TEMPORARY, EXCEPTION];
    await morning(...kinds);
    const reader = await newUser(admin, 'ntfempofficer', ['HR']); // after that morning, so that only what follows is theirs
    let from = 0;
    for (const n of [2, 5, 11]) {
      const some = people.slice(from, from += n);
      sql(`update hr."AspNetUsers" set "LockoutEnd" = now() + interval '20 minutes' where "Id" in (${ids(some)})`);
      givenSignIn(1, ...some);
      passwordSet(3, ...some);
      sql(`update hr.user_permission_overrides set "ExpiresAt" = now() + interval '3 days' where "UserId" in (${ids(some)})`);
      await morning(...kinds);
      const has = async (total, kind) => (await mine(reader.token, kind)).find((r) => r.total === total)?.titleAr;
      eq((await Promise.all([LOCKED, ...kinds].map((k) => has(n, k)))).join(' / '), texts[n].join(' / '), `${n} of each`);
    }
  });

  const note = `KPROOF ntfemp ${f.tag}`;
  const idOf = (r) => r.id ?? r;
  const order = async (token) => idOf(await api('POST', '/api/inventory/purchase-orders', token, { warehouseId: f.ids.main, supplierId: null, notes: note }));
  const lending = async (token) => idOf(await api('POST', '/api/inventory/lendings', token, {
    familyId: f.ids.beneficiary, beneficiaryId: null, warehouseId: f.ids.main, purpose: note, periodType: 'Open', lentOn: null,
    expectedReturnDate: null, receiverName: 'KPROOF مستلم', receiverNationalId: null, receiverPhone: null, isHistorical: false, notes: note, unitIds: null,
  }, [201]));
  /** The database is told that these were made some days ago. */
  const madeAgo = (days, table, ...records) => sql(`update ${table} set "CreatedAtUtc" = "CreatedAtUtc" - interval '${days} days' where "Id" in (${records.map((id) => `'${id}'`).join(', ')})`);
  const [ORDERS, LENDINGS] = ['inv."PurchaseOrders"', 'inv."Lendings"'];

  await s.proof(8, 'My unfinished drafts of eight kinds, after three days, told to me alone', async () => {
    const maker = await newUser(admin, 'ntfempmaker', ['InventoryManager', 'KitchenManager', 'FinanceManager']);
    const colleague = await newUser(admin, 'ntfempcolleague', ['InventoryManager']);
    const { token } = maker;
    const item = await f.product('NTFEMP');
    const meal = (await api('POST', '/api/kitchen/meals', admin, {
      nameAr: `KPROOF-وجبة NTFEMP ${f.tag}`, categoryId: null, unitLabel: 'وجبة', shelfLife: 6, shelfLifeUnit: 'Hours', description: note })).id;
    const version = (await api('POST', `/api/kitchen/meals/${meal}/recipe-versions`, admin, { nameAr: 'وصفة NTFEMP', mode: 'PerMeal', yieldServings: 1, copyFromVersionId: null })).id;
    await api('POST', `/api/kitchen/recipe-versions/${version}/ingredients`, admin, { itemId: item, uomId: null, qty: 0.1, notes: null });
    await api('POST', `/api/kitchen/recipe-versions/${version}/activate`, admin, {});
    const fund = (await api('POST', '/api/finance/funds', token, { code: `NTFE${f.tag}`.slice(0, 20), nameAr: `KPROOF-صندوق NTFEMP ${f.tag}`, notes: null }, [201])).id;
    const box = async (name) => createAccount(token, { nameAr: `KPROOF-خزينة ${name} NTFEMP ${f.tag}`, fundId: fund });
    const account = await box('أولى');
    const loans = await setup(f, token, 'NTFEMP');
    const productId = await product(f, token, { name: 'منتج NTFEMP', amount: 1000, rate: 0, months: 10 });

    const made = {
      'inv."StockDocuments"': await f.receipt(f.ids.main, [[item, 1, 5]], { token, confirm: false }),
      'fin."FinancialTransactions"': idOf(await api('POST', '/api/finance/incomes', token, {
        date: today(), amount: 10, accountId: account, fundId: fundOf(account), categoryId: categoryId('DONATIONS'), paymentMethod: null, sourceSupplierId: null,
        sourceText: 'KPROOF', reference: null, notes: note,
      }, [201])),
      [ORDERS]: await order(token),
      [LENDINGS]: await lending(token),
      'fin."Loans"': await registerLoan(token, { borrowerId: (await borrower(f, token, { ...loans, name: 'مقترض NTFEMP' })).id, productId, projectId: loans.project }),
      'fin."Reconciliations"': idOf(await api('POST', '/api/finance/reconciliations', token, { accountId: await box('ثانية'), kind: 'CashCount', asOfDate: today(), notes: note })),
      'kit."MealDistributions"': idOf(await api('POST', '/api/kitchen/meal-distributions', token, {
        mode: 'Bulk', recipientNote: note, plannedDate: today(), lines: [{ mealId: meal, familyId: null, quantity: 3, overrideBatchId: null }],
      })),
    };
    const line = idOf(await api('POST', '/api/kitchen/production-lines', token, {
      mealId: meal, servings: 5, plannedDate: dayOffset(1), recipeVersionId: null, sponsorSupplierId: null, fundId: null, warehouseId: null, nameAr: null, notes: note,
    }, [201]));
    const [young, theirs, admins] = [await order(token), await order(colleague.token), await order(admin)];
    for (const [table, id] of Object.entries(made)) madeAgo(3, table, id);
    // A line's age is that of its first status row, in a table that only takes rows; no user can make a line that is days old. So it is given
    // an earlier first row, by the same person.
    sql(`insert into kit."ProductionLineStatusHistory" ("Id", "LineId", "FromStatus", "ToStatus", "EmployeeId", "AtUtc")
      select gen_random_uuid(), "LineId", null, "ToStatus", "EmployeeId", "AtUtc" - interval '3 days'
      from kit."ProductionLineStatusHistory" where "LineId" = '${line}' and "FromStatus" is null`);
    madeAgo(2, ORDERS, young);
    madeAgo(3, ORDERS, theirs, admins);
    await morning(DRAFTS);

    const [row, ...more] = await mine(token, DRAFTS);
    eq(`${row?.titleAr} | ${row?.module} ${row?.total} ${more.length}`, '8 مسودات لك بانتظار الإكمال | me 8 0', 'the text');
    const { records } = await one(token, row.id);
    eq(records.map((r) => r.nameAr).sort().join(' / '),
      ['أمر شراء', 'إعارة', 'استلام مشتريات', 'بند إنتاج', 'جرد خزينة', 'صرف وجبات', 'قبض', 'قرض حسن'].sort().join(' / '), 'the kinds of document, and nothing else');
    eq(records.map((r) => r.recordId).sort().join(), [...Object.values(made), line].sort().join(), 'the drafts themselves');
    eq(said(await mine(colleague.token, DRAFTS)), 'مسودة لك بانتظار الإكمال | أمر شراء', 'a colleague has their own alone');
    const [own] = await mine(admin, DRAFTS);
    eq((await one(admin, own.id)).records.map((r) => r.recordId).join(), admins, '«مدير النظام» has their own alone');

    await api('PUT', `/api/inventory/purchase-orders/${made[ORDERS]}/cancel`, token, { reason: note }, [200, 204]);
    await waitFor(async () => (await mine(token, DRAFTS))[0].remaining === 7, 'one is no draft any more', 30000);
  });

  await s.proof(9, 'Only what I may still finish', async () => {
    const stopped = await newUser(admin, 'ntfempstopped', ['InventoryManager']);
    const [ordered, lent] = [await order(stopped.token), await lending(stopped.token)];
    madeAgo(3, ORDERS, ordered);
    madeAgo(3, LENDINGS, lent);
    await api('POST', `/api/employees/${stopped.id}/permissions/deny`, admin, { permission: 'Inventory.PurchaseOrders.Manage', reason: 'KPROOF', expiresAt: null }, [204]);
    await morning(DRAFTS);
    const token = await userToken(admin, stopped);
    eq(said(await mine(token, DRAFTS)), 'مسودة لك بانتظار الإكمال | إعارة', 'the order is not theirs to finish');
  });

  await s.proof(10, '39 says how many', async () => {
    const texts = { 2: 'مسودتان لك بانتظار الإكمال', 5: '5 مسودات لك بانتظار الإكمال', 11: '11 مسودة لك بانتظار الإكمال' };
    const people = [];
    for (const n of [2, 5, 11]) {
      const person = await newUser(admin, 'ntfempmany', ['InventoryManager']);
      const drafts = [];
      while (drafts.length < n) drafts.push(await order(person.token));
      madeAgo(3, ORDERS, ...drafts);
      people.push([n, person]);
    }
    await morning(DRAFTS);
    for (const [n, person] of people) eq((await mine(person.token, DRAFTS)).map((r) => r.titleAr).join(), texts[n], `${n} drafts`);
  });

  return s.results;
}
