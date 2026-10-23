// FAM-A1 (plan §5 proofs): creates KPROOF-FAM-* beneficiaries THROUGH THE PRE-FAM API, so the FamiliesV1 migration is
// proved against realistic rows - every national-id shape the duplicate rule and the normaliser must handle, an inactive
// row, a hand-typed date of birth, case types and attachments. Run once, at the commit BEFORE FamiliesV1 (the old create
// contract: nationalId / dateOfBirth on the beneficiary). Idempotent by tag: rerunning with the same AMS_FAM_TAG skips.
//
//   AMS_KPROOF_CONFIRM=ams_modular node scripts/fam/seed-pre-a1.mjs
//
// Credentials come from the environment at runtime only (lib.mjs); nothing is written to a file.
import { api, adminToken, sql1, log } from '../kproof/proofs/lib.mjs';

const API_URL = process.env.AMS_API_URL ?? 'http://localhost:5280';

const tag = process.env.AMS_FAM_TAG ?? 'A1';
const admin = await adminToken();
if (sql1(`select count(*) from ben."Beneficiaries" where "FullNameAr" like 'KPROOF-FAM-${tag} %'`) !== '0') {
  log(`seed-pre-a1: tag ${tag} already seeded - nothing to do`);
  process.exit(0);
}

const social = (await api('POST', '/api/social-statuses', admin, { nameAr: `KPROOF-FAM-${tag} أرملة` })).id;
const caseA = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-FAM-${tag} أيتام` })).id;
const caseB = (await api('POST', '/api/case-types', admin, { nameAr: `KPROOF-FAM-${tag} غارمين` })).id;

// [label, nationalId (as typed), dateOfBirth, active, phone, caseTypes]
const rows = [
  ['محمد علي', '29001011234567', null, true, '01001234567', [caseA]], // valid; derived DOB 1990-01-01
  ['أحمد حسن (مكرر غير نشط)', '28501011234561', null, false, null, [caseA]], // inactive twin of the next row
  ['أحمد حسن', '28501011234561', null, true, null, [caseA, caseB]], // the same id, active: allowed pre-FAM
  ['فاطمة محمود (مسافات)', ' 29505051234562 ', null, true, null, [caseB]], // padded
  ['سعاد إبراهيم (أرقام عربية)', '٢٩٨٠٣٠٣١٢٣٤٥٦٣', null, true, null, [caseA]], // Arabic-Indic digits
  ['خالد يوسف (شرطة)', '2990707-1234564', null, true, null, [caseA]], // a dash
  ['منى سالم (تكرار بعد التوحيد)', '٢٩٩٠٧٠٧١٢٣٤٥٦٤', null, false, null, [caseB]], // = the dash row once normalised; inactive
  ['حسين كامل (رقم غير صالح)', '12345', null, true, null, [caseA]], // malformed - a warning only
  ['زينب عادل (تاريخ ميلاد يدوي)', '30001011234565', '2000-02-02', true, null, [caseA]], // hand-typed DOB disagrees
  ['عمر فاروق (بلا رقم)', null, '1975-06-15', true, '01112223334', [caseB]], // no id, hand DOB
  ['ليلى شريف (فارسي)', '۲۹۶۱۲۱۲۱۲۳۴۵۶۶', null, false, null, [caseA]], // Persian digits; inactive
  ['سامي نبيل (رقم فارغ)', '   ', null, true, null, [caseA]], // blank -> null (rv3 rule)
];

const ids = [];
for (const [label, nationalId, dateOfBirth, active, phone, caseTypeIds] of rows) {
  const id = (await api('POST', '/api/beneficiaries', admin, {
    fullNameAr: `KPROOF-FAM-${tag} ${label}`, nationalId, dateOfBirth, phone, socialStatusId: social, householdSize: 4,
    address: 'KPROOF', notes: null, caseTypeIds, priorityId: null,
  }, [201])).id;
  // the inactive twin must be deactivated before its active copy is created (the pre-FAM filtered index)
  if (!active) await api('PUT', `/api/beneficiaries/${id}/active`, admin, { isActive: false }, [204]);
  ids.push(id);
}

// two attachments, so the attachments checksum is over real rows
for (const id of ids.slice(0, 2)) {
  const form = new FormData();
  form.append('title', `KPROOF-FAM-${tag} مرفق`);
  form.append('file', new Blob([new Uint8Array([0x25, 0x50, 0x44, 0x46, 0x2d, 0x31, 0x2e, 0x34, 0x0a, 0x25, 0x25, 0x45, 0x4f, 0x46])], { type: 'application/pdf' }), 'kproof.pdf');
  const r = await fetch(`${API_URL}/api/beneficiaries/${id}/attachments`, { method: 'POST', headers: { Authorization: `Bearer ${admin}` }, body: form });
  if (r.status !== 201 && r.status !== 200) throw new Error(`attachment upload ${r.status} ${await r.text()}`);
}

log(`seed-pre-a1: tag ${tag}: ${ids.length} beneficiaries, 2 attachments, social ${social}, case types ${caseA} ${caseB}`);
