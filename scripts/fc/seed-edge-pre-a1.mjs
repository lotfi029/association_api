// FC A0 (review F5a): seeds the EDGE CASES FamilyRenameV1 must carry, THROUGH THE PRE-A1 API (the FAM contract:
// /api/beneficiaries + head/members) - plus raw SQL only where the API refuses by design (a family with no head). Then it
// quotes a count per case and fails if any case has 0 rows. Idempotent by tag (rerun = counts only).
//
//   AMS_KPROOF_CONFIRM=ams_modular node scripts/fc/seed-edge-pre-a1.mjs
//
// Cross-module rows (sponsorship with a member, borrower, payee, distribution, return, meal line) come from the fam and
// bs proof suites (`node scripts/kproof/proofs/run.mjs fam bs`), which create them for real through each module; this
// script only checks that they exist. Two active heads in one family are impossible (UX_FamilyMembers_ActiveHead and
// CK_FamilyMembers_HeadActive) - reported as "impossible", not seeded.
import { api, adminToken, sql, sql1, log } from '../kproof/proofs/lib.mjs';

const tag = process.env.AMS_FC_TAG ?? 'E1';
const name = (s) => `KPROOF-FC-${tag} ${s}`;
const admin = await adminToken();

if (sql1(`select count(*) from ben."Beneficiaries" where "FullNameAr" like 'KPROOF-FC-${tag} %'`) === '0') {
  const social = (await api('GET', '/api/beneficiaries/lookups/social-statuses', admin))[0].id;
  const caseType = (await api('GET', '/api/beneficiaries/lookups/case-types', admin))[0].id;
  const head = (n, nid, extra = {}) => ({ fullNameAr: n, relation: 'Head', gender: 'Male', nationalId: nid, ...extra });
  const member = (n, rel, gender, nid, extra = {}) => ({ fullNameAr: n, relation: rel, gender, nationalId: nid, ...extra });
  const serial = () => String(Math.floor(Math.random() * 9000) + 1000);

  // 1) a family whose members carry every identity shape the A1 rules must keep readable
  const f1 = (await api('POST', '/api/beneficiaries', admin, {
    fullNameAr: name('أسرة الحالات'), socialStatusId: social, caseTypeIds: [caseType],
    head: head(name('رب الأسرة'), `2850101${'01'}${serial()}1`.slice(0, 14)),
    members: [
      member(name('بلا رقم قومي'), 'Son', 'Male', null, { dateOfBirth: '2010-05-05' }),
      member(name('رقم بقرن خاطئ'), 'Daughter', 'Female', `4120202${'01'}${serial()}2`.slice(0, 14)),
      member(name('رقم بتاريخ غير موجود'), 'Son', 'Male', `3080230${'01'}${serial()}3`.slice(0, 14)),
      member(name('رقم قصير'), 'Daughter', 'Female', '12345'),
      member(name('ميلاد مكتوب يخالف الرقم'), 'Wife', 'Female', `2900303${'01'}${serial()}2`.slice(0, 14), { dateOfBirth: '1991-01-01' }),
    ],
  })).id ?? null;
  log(`edge family ${f1 ?? '(id in Location)'}`);

  // 2) an inactive family (IsActive=false today; Status=Inactive after A1)
  const f2 = (await api('POST', '/api/beneficiaries', admin, {
    fullNameAr: name('أسرة غير نشطة'), socialStatusId: social, caseTypeIds: [caseType],
    head: head(name('رب أسرة غير نشطة'), `2800606${'02'}${serial()}1`.slice(0, 14)),
  }));
  const f2id = f2.id ?? sql1(`select "Id" from ben."Beneficiaries" where "FullNameAr" = '${name('أسرة غير نشطة')}'`);
  await api('PUT', `/api/beneficiaries/${f2id}/active`, admin, { isActive: false });

  // 3) a family with NO head - the API refuses this by design, so SQL (test data only)
  sql(`insert into ben."Beneficiaries" ("Id","BeneficiaryNumber","FullNameAr","SocialStatusId","RegisteredOn","IsActive","CreatedAtUtc")
       values (gen_random_uuid(), 'BEN_' || lpad(nextval('ben.ben_number_seq')::text, 4, '0'), '${name('أسرة بلا رب')}',
               '${social}', current_date, true, now())`);
}

const P = `'KPROOF-FC-${tag} %'`;
const cases = [
  ['family without a head', `select count(*) from ben."Beneficiaries" b where not exists (select 1 from ben."FamilyMembers" m where m."FamilyId" = b."Id" and m."IsHead" and m."Status" = 1)`],
  ['family IsActive=false', `select count(*) from ben."Beneficiaries" where not "IsActive"`],
  ['member without national id', `select count(*) from ben."FamilyMembers" where "NationalId" is null`],
  ['member with malformed national id (not 14 digits)', `select count(*) from ben."FamilyMembers" where "NationalId" !~ '^[0-9]{14}$'`],
  ['member with a 14-digit id that fails the century/date rules', `select count(*) from ben."FamilyMembers" where "NationalId" ~ '^[0-9]{14}$' and (left("NationalId",1) not in ('2','3') or substr("NationalId",4,4) in ('0230','0231','0431','0631','0931','1131'))`],
  ['member with typed DOB != NID-derived', `select count(*) from ben."FamilyMembers" where "NationalId" ~ '^[23][0-9]{13}$' and "DateOfBirth" is not null and to_char("DateOfBirth",'YYMMDD') <> substr("NationalId",2,6)`],
  ['family case-type links', `select count(*) from ben."BeneficiaryCaseTypes"`],
  ['attachments', `select count(*) from ben."BeneficiaryAttachments"`],
  ['fin.Sponsorships (family)', `select count(*) from fin."Sponsorships"`],
  ['fin.Sponsorships with MemberId', `select count(*) from fin."Sponsorships" where "MemberId" is not null`],
  ['fin.SponsorshipEvents', `select count(*) from fin."SponsorshipEvents"`],
  ['fin.Borrowers with BeneficiaryId', `select count(*) from fin."Borrowers" where "BeneficiaryId" is not null`],
  ['fin.FinancialTransactions payee', `select count(*) from fin."FinancialTransactions" where "PayeeBeneficiaryId" is not null`],
  ['inv.Distributions', `select count(*) from inv."Distributions"`],
  ['inv.StockReturns with BeneficiaryId', `select count(*) from inv."StockReturns" where "BeneficiaryId" is not null`],
  ['kit.MealDistributionLines with BeneficiaryId', `select count(*) from kit."MealDistributionLines" where "BeneficiaryId" is not null`],
];
let missing = 0;
for (const [label, q] of cases) {
  const n = Number(sql1(q));
  log(`${n >= 1 ? 'ok ' : 'MISSING'} ${label}: ${n}`);
  if (n < 1) missing++;
}
log('impossible (by constraint): two active heads in one family - UX_FamilyMembers_ActiveHead + CK_FamilyMembers_HeadActive');
log(`edge rows tagged ${P}: ${sql1(`select count(*) from ben."Beneficiaries" where "FullNameAr" like ${P}`)} families`);
if (missing) { log(`${missing} case(s) missing - run: node scripts/kproof/proofs/run.mjs fam bs`); process.exit(1); }
