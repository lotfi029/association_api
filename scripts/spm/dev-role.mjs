// SPM (owner revision S3): a DEV-ONLY role made at RUNTIME for the Health proofs and the acceptance walk - a social worker
// without Members.Health: Beneficiaries view/update + Finance.Sponsorships.View/Manage. Never a migration, never a committed
// grant: it lives only in the dev database this is run against (kproof target guard). Idempotent.
//   node scripts/spm/dev-role.mjs        (prints the user name only)
import { api, log, sql1 } from '../kproof/proofs/lib.mjs';
import { newUser } from '../kproof/proofs/rvlib.mjs';
import { userToken } from '../kproof/proofs/lib.mjs';

export const DEV_ROLE = 'SPM-DEV-SocialWorker';
// Arabic only on screen (w12 sweeps /roles with latinWords()).
const DEV_ROLE_AR = 'باحث اجتماعي (تجريبي)';
const DEV_ROLE_DESCRIPTION = 'دور تجريبي للتطوير فقط، يُنشأ عند التشغيل، بلا صلاحية البيانات الصحية';
const PERMISSIONS = [
  'Inventory.Beneficiaries.View',
  'Inventory.Beneficiaries.Update',
  'Finance.Sponsorships.View',
  'Finance.Sponsorships.Manage',
  // the seeded-role invariants (bs A3.5): a role with Beneficiaries.View/Update holds the attachment permissions too
  'Inventory.Beneficiaries.Attachments.View',
  'Inventory.Beneficiaries.Attachments.Manage',
];

export async function ensureDevRole(admin) {
  let role = (await api('GET', '/api/roles', admin)).find((r) => r.name === DEV_ROLE);
  if (!role) {
    await api('POST', '/api/roles', admin, { name: DEV_ROLE, nameAr: DEV_ROLE_AR, description: DEV_ROLE_DESCRIPTION }, [200, 201]);
    role = (await api('GET', '/api/roles', admin)).find((r) => r.name === DEV_ROLE);
    log(`created dev role ${DEV_ROLE}`);
  }
  await api('PUT', `/api/roles/${role.id}`, admin, { name: DEV_ROLE, nameAr: DEV_ROLE_AR, description: DEV_ROLE_DESCRIPTION }, [200, 204]);
  await api('PUT', `/api/roles/${role.id}/permissions`, admin, { permissions: PERMISSIONS }, [200, 204]);
  const existing = sql1(`select u."Id" || ' | ' || u."UserName" from hr."AspNetUsers" u join hr."AspNetUserRoles" ur on ur."UserId" = u."Id" join hr."AspNetRoles" r on r."Id" = ur."RoleId" where r."Name" = '${DEV_ROLE}' order by u."Id" limit 1`);
  if (existing) {
    const [id, userName] = existing.split(' | ');
    return { id, userName, token: await userToken(admin, { id, userName }) };
  }
  return newUser(admin, 'SPM-DEV', [DEV_ROLE]);
}

if (import.meta.url === `file://${process.argv[1]}`) {
  const { adminToken } = await import('../kproof/proofs/lib.mjs');
  const u = await ensureDevRole(await adminToken());
  log(`dev role user: ${u.userName}`);
}
