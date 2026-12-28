// «معدّل» and restoring a default role (association_docs#185): GET /api/roles/{id} says `defaultPermissions`, what
// restore-defaults would set. Proofs:
//   1  each of the 15 default roles: defaultPermissions, with what they imply, = effectivePermissions exactly when matchesDefault
//      is true; the list says the same matchesDefault; an added role has null
//   2  a default role with one permission added and one removed no longer matches; restoring it gives exactly what
//      defaultPermissions said before, and it matches again
//   3  taking away a permission that another one of the role implies changes nothing it allows: it still matches, in the list too
// The roles proofs 2 and 3 change are restored even when a step fails. Who may restore is rr 4.
import { api, eq, EXPECTED_ROLE_CLAIMS, log, ok, suite } from './lib.mjs';

const joined = (names) => [...names].toSorted().join();

export default async function hrrestore(f) {
  const s = suite('hrrestore');
  const { admin } = f.tokens;
  const implied = new Map((await api('GET', '/api/permissions/catalog', admin)).map((p) => [p.permission, p.impliedBy]));
  /** The permissions and everything they imply, worked out from the catalog and not by the role read. */
  const expand = (names) => {
    const all = new Set(names); // a Set also visits what is added while it is walked
    for (const name of all) if (implied.get(name)) all.add(implied.get(name));
    return all;
  };
  const roles = () => api('GET', '/api/roles', admin);
  const read = (id) => api('GET', `/api/roles/${id}`, admin);
  const inList = async (id) => (await roles()).find((r) => r.id === id).matchesDefault;
  const set = (id, permissions) => api('PUT', `/api/roles/${id}/permissions`, admin, { permissions }, [200, 204]);
  const restore = (id) => api('POST', `/api/roles/${id}/restore-defaults`, admin, undefined, [204]);
  /** The rule of proof 1 on one role. */
  const agrees = async (role, label) => {
    eq(joined(expand(role.defaultPermissions)) === joined(role.effectivePermissions), role.matchesDefault, `${label}: the same permissions = matchesDefault`);
    eq(await inList(role.id), role.matchesDefault, `${label}: the list agrees`);
  };

  await s.proof(1, 'defaultPermissions with what they imply = effectivePermissions exactly when matchesDefault; null for an added role', async () => {
    const defaults = (await roles()).filter((r) => r.isDefault);
    eq(joined(defaults.map((r) => r.name)), joined(Object.keys(EXPECTED_ROLE_CLAIMS)), 'the 15 default roles');
    for (const { id, name } of defaults) {
      const role = await read(id);
      eq(role.defaultPermissions.length, EXPECTED_ROLE_CLAIMS[name], `${name}: as given, not expanded`);
      await agrees(role, name);
    }
    log(`hrrestore 1: ${defaults.filter((r) => r.matchesDefault).length} of ${defaults.length} match`);
    const added = await api('POST', '/api/roles', admin, {
      name: `KPROOF-RESTORE-${f.tag}`, nameAr: `KPROOF-دور مضاف ${f.tag}`, description: 'KPROOF #185',
    }, [201]);
    const role = await read(added.id);
    eq(role.defaultPermissions, null, 'an added role: defaultPermissions');
    eq(role.matchesDefault, null, 'an added role: matchesDefault');
  });

  await s.proof(2, 'Restoring a changed role gives exactly what defaultPermissions said', async () => {
    const { id } = (await roles()).find((r) => r.name === 'BeneficiaryOfficer');
    const [added, removed] = ['Finance.Loans.View', 'Inventory.Beneficiaries.Export'];
    let said;
    try {
      await restore(id); // from a known start, whatever an earlier run left
      const start = await read(id);
      ok(!start.effectivePermissions.includes(added) && start.permissions.includes(removed), 'setup: the two permissions');
      await set(id, [...start.permissions.filter((p) => p !== removed), added]);
      const changed = await read(id);
      eq(changed.matchesDefault, false, 'changed');
      await agrees(changed, 'changed');
      const could = expand(changed.defaultPermissions);
      eq(changed.effectivePermissions.filter((p) => !could.has(p)).join(), added, 'what the role has more');
      eq([...could].filter((p) => !changed.effectivePermissions.includes(p)).join(), removed, 'what the role lacks');
      eq(joined(changed.defaultPermissions), joined(start.defaultPermissions), 'the change did not touch the definition');
      said = changed.defaultPermissions;
    } finally {
      await restore(id);
    }
    const after = await read(id);
    eq(joined(after.permissions), joined(said), 'restored = what it said before');
    eq(after.matchesDefault, true, 'matches again');
    await agrees(after, 'restored');
  });

  await s.proof(3, 'A role without a permission that another of its own implies still matches', async () => {
    const { id } = (await roles()).find((r) => r.name === 'LoansOfficer');
    const view = 'Finance.Loans.View';
    try {
      await restore(id);
      const start = await read(id);
      await set(id, start.permissions.filter((p) => p !== view));
      const without = await read(id);
      ok(!without.permissions.includes(view) && without.effectivePermissions.includes(view), 'not given, and still allowed');
      eq(without.matchesDefault, true, 'still matches');
      await agrees(without, 'without it');
    } finally {
      await restore(id);
    }
    eq(joined((await read(id)).permissions), joined((await read(id)).defaultPermissions), 'restored');
  });

  return s.results;
}
