// RV1-RV6 (API review fixes): shared helpers for the rv<n> proof runners. KPROOF data only, built through the API; nothing
// is deleted. Every employee, department and leave a proof needs is fresh per run (a KPROOF-RV tag), so runs never depend on
// each other. Passwords stay in memory (lib.mjs userToken).

import { api, fail, log, request, sql, sql1, userToken } from './lib.mjs';

const tagOf = () => Date.now().toString(36).toUpperCase() + Math.floor(Math.random() * 1296).toString(36).toUpperCase();

/** A structurally valid national id (century 2, 1990-01-01, governorate 01) not used by any employee. */
export function freshNationalId() {
  for (let i = 0; i < 50; i++) {
    const serial = String(Math.floor(Math.random() * 10000)).padStart(4, '0');
    const nid = `290010101${serial}1`;
    if (!sql1(`select 1 from hr."AspNetUsers" where "NationalId" = '${nid}'`)) return nid;
  }
  return fail('no free national id after 50 tries');
}

let refs;
async function employeeRefs(admin) {
  if (refs) return refs;
  const department = (await api('GET', '/api/departments', admin)).find((d) => d.isActive);
  if (!department) fail('no active department');
  refs = { department };
  return refs;
}

/** A fresh department (KPROOF-RV). Returns its id. */
export async function newDepartment(admin, label) {
  const tag = tagOf();
  return (await api('POST', '/api/departments', admin, { code: `RV${tag}`.slice(0, 20), nameAr: `KPROOF-RV قسم ${label} ${tag}` }, [201])).id;
}

/** The Arabic name each employee label carries: the label itself stays ASCII (it builds the e-mail and the English name),
 * the Arabic name fields stay Arabic — the web's Arabic-only sweeps read them on every employee, leave and Home screen. */
const EMPLOYEE_NAME_AR = {
  pkt1officer: 'مسؤول كفالات', sfd1a: 'محاسب صندوق أ', sfd1none: 'محاسب بلا صندوق',
  target: 'مستهدف', 'FC1-NOHEALTH': 'بلا صحة', 'FC2-NOSET': 'بلا إعدادات', 'FCFIX-NOHEALTH': 'مراجعة بلا صحة', 'FCFIX-EXPORT': 'مراجعة تصدير', 'FCFIX2-NOHEALTH': 'مراجعة ثانية بلا صحة', 'SPN6-NOHEALTH': 'كفالة بلا صحة', sk: 'أمين مخزن', owner: 'مالك', colleague: 'زميل', manager: 'مدير', othermgr: 'مدير آخر',
  m2victim: 'متأثر', rv1admin: 'مدير نظام', rv1plain: 'موظف عادي', rv1temp: 'مدير نظام مؤقت', rv1denied: 'ممنوع من صلاحيات دوره', rv1viewer: 'موارد بشرية يعرض الأدوار', stamp: 'ختم', kind: 'نوع', race: 'تزامن', rv2event: 'حدث', rv3op: 'مشغّل',
  'rv6-events': 'أحداث', 'rv6-implied': 'ضمني', 'rv6-suspended': 'موقوف', 'rv6-active': 'نشط', 'rv6-leave': 'إجازة',
  'rv6-nopass': 'بلا كلمة مرور', 'SPM-DEV': 'باحث اجتماعي تجريبي',
  'ld1-custom': 'دور مخصص',
  kxf2op: 'مشغّل المطابخ',
  famhealth: 'بلا صلاحية صحية', nwfstepdraft: 'يعد إذن الصرف بلا إكمال', nwfstepread: 'قارئ أسر بلا صحة', nwfexport: 'تصدير بلا صحة', nwfnohealth: 'قارئ بلا صحة', nwfupdnohealth: 'محرر بلا صحة', nwfcreate: 'منشئ بلا ترحيل', nwfkeep: 'حافظ احتياجات الصرف', nwfnoview: 'منشئ بلا عرض المستفيدين', nwfdraft: 'منشئ مسودات', nwffin: 'محاسب بلا ترحيل', nwfprevkeep: 'كاتب معاينة المخزن', nwfprevclerk: 'كاتب معاينة المالية', nwfturnstore: 'أمين مخزن الاحتياجات', nwfturnmoney: 'محاسب الاحتياجات', nwfundohalf: 'عاكس بلا ترحيل', nwfturnrec: 'مسجل الاحتياجات', nwflockfin: 'كاتب مسودات الاحتياج', nwffinnoview: 'محاسب بلا عرض المستفيدين', nwffinscope: 'محاسب خارج الصندوق', nwffinblind: 'محاسب بلا صحة', nwfmover: 'ناقل بلا صحة', nwfnoboard: 'بلا عرض الاحتياجات',
  nwfnowread: 'قارئ قائمة الأسر', nwfnowstore: 'أمين مخزن قائمة الأسر',
  nwfaidread: 'قارئ المساعدات', nwfaidstore: 'أمين مخزن المساعدات', nwfaidnone: 'بلا أسر', nwflendread: 'قارئ العهد', spnaidstore: 'أمين مخزن الكفالات', spnaidsps: 'قارئ الكفالات',
  fama6view: 'عارض الكفالات',
  exbkeeper: 'أمين مخزن بلا تصدير', exbexport: 'مصدّر الأسر بلا صحة',
  op80forced: 'مطالب بتغيير كلمة المرور',
  fmo1sps: 'قارئ مال الأسر',
  op120first: 'صاحب المسودات الأول', op120second: 'صاحب المسودات الثاني', op120scoped: 'محاسب صندوق المسودات',
  lwo1ask: 'طالب الإعفاء',
  lpd1post: 'مرحل الحركات',
  acw1scoped: 'مدير صندوق واحد',
  fbl1scoped: 'مدير رصيد صندوق واحد',
  fdp1scoped: 'مدير مستندات صندوق واحد',
  sum1scoped: 'مدير ملخص صندوق واحد', sum1reader: 'قارئ التقارير بلا قروض', sum1none: 'بلا صلاحيات الملخص',
  fck1scoped: 'مدير صندوق آخر', fck1kitchen: 'مستلم مشتريات المطبخ', fck1sponsor: 'مسؤول كفالات الصندوق', fck1clerk: 'كاتب صرف بلا ترحيل',
  rvp1half: 'عاكس بلا صلاحية ترحيل',
  mcb1scoped: 'مدير خزائن صندوق واحد',
  cfd1none: 'بلا صلاحية نقل المستندات',
  ntfopened: 'فتح الإشعار', ntfunopened: 'لم يفتح الإشعار', ntflate: 'جاء بعد الإشعار', ntfagain: 'قارئ العائد', ntfwitness: 'شاهد الإشعار', ntfholder: 'صاحب صلاحية جديدة', ntfkept: 'قارئ القديم', ntfkeptother: 'قارئ القديم الثاني',
  ntfpart: 'قارئ البقية', ntffilter: 'قارئ التصفية', ntflost: 'فقد الصلاحية', ntfbell: 'طاه له الجرس', ntfreader: 'قارئ الإشعارات', ntfone: 'أمين الإشعار الأول', ntfother: 'أمين الإشعار الثاني', ntfoutsider: 'طباخ بلا إشعار', ntfkeeper: 'أمين مخزن الإشعارات', ntfgiven: 'يطلب باستثناء', ntfdenied: 'ممنوع من الطلب', ntfdeniedview: 'ممنوع من عرض الأوامر', ntfcook: 'طاهي الإشعارات', ntfsuspended: 'أمين مخزن موقوف',
  ntflend: 'أمين الإعارات', ntflendmanager: 'مدير الإعارات', ntflendcook: 'طاه بلا إعارات', ntflendlost: 'أمين فقد الإعارات',
};

/** Arabic names for the employee labels of one runner, so that each runner keeps its own names in its own file. */
export function employeeNames(names) {
  Object.assign(EMPLOYEE_NAME_AR, names);
}

/** A fresh employee; `departmentId` defaults to any active department. Returns { id, userName, email }. */
export async function newEmployee(admin, label, { departmentId, email = true } = {}) {
  const nameAr = EMPLOYEE_NAME_AR[label] ?? fail(`rvlib: no Arabic name for the employee label «${label}» (add it to EMPLOYEE_NAME_AR)`);
  const r = await employeeRefs(admin);
  const tag = tagOf();
  const mail = email ? `kproof.rv.${label}.${tag}@local`.toLowerCase() : null;
  const id = (await api('POST', '/api/employees', admin, {
    firstNameAr: 'KPROOF-RV', lastNameAr: `${nameAr} ${tag}`, nationalId: freshNationalId(), departmentId: departmentId ?? r.department.id,
    hireDate: '2026-01-01', notes: 'KPROOF RV', email: mail, phoneNumber: null,
    dateOfBirth: null, address: null,
  }, [201])).id;
  const userName = sql1(`select "UserName" from hr."AspNetUsers" where "Id" = '${id}'`);
  return { id, userName, email: mail };
}

export const roleId = async (admin, name) => (await api('GET', '/api/roles', admin)).find((r) => r.name === name)?.id ?? fail(`role ${name} not found`);

export async function giveRole(admin, employeeId, roleName) {
  await api('POST', `/api/employees/${employeeId}/roles/${await roleId(admin, roleName)}`, admin, undefined, [200, 201, 204]);
}

/** A fresh employee with system access (kproof password), the given roles, logged in AFTER the roles. */
export async function newUser(admin, label, roles = [], opts = {}) {
  const emp = await newEmployee(admin, label, opts);
  await userToken(admin, emp); // grants access, sets the kproof password
  for (const role of roles) await giveRole(admin, emp.id, role);
  return { ...emp, token: await userToken(admin, emp) };
}

export async function setManager(admin, departmentId, managerId) {
  await api('PUT', `/api/departments/${departmentId}/manager`, admin, { managerId }, [204]);
}

/** Calls the API and returns { status, code, data } without failing - for race/exploit checks. */
export async function attempt(method, path, token, body) {
  const r = await request(method, path, { token, body });
  const code = r.data && typeof r.data === 'object' ? r.data.title : undefined;
  log(`  ${method} ${path} -> ${r.status} ${code ?? ''}`);
  return { status: r.status, code, data: r.data };
}

export { sql, sql1 };

/**
 * The fixture's tokens are minted once at the start of the run; by the time the rv runners start they can be past the
 * 15-minute access-token lifetime. Re-issues them in place (the fixture helpers read f.tokens too).
 */
export async function refreshTokens(f) {
  const { adminToken } = await import('./lib.mjs');
  f.tokens.admin = await adminToken();
  for (const key of ['km', 'cook', 'sk', 'hr', 'im']) f.tokens[key] = await userToken(f.tokens.admin, f.users[key]);
  return f.tokens;
}
