namespace SharedKernel;

/// <summary>
/// Marks an entity whose tracked changes <c>AuditSaveChangesInterceptor</c> writes to
/// <c>shared.audit_logs</c>. The interceptor sees only the change tracker, so a set-based write
/// (<c>ExecuteUpdate</c>/<c>ExecuteDelete</c>/raw SQL) on an auditable entity leaves no audit row.
/// <para>
/// <b>RV2 (X-M3): the enumerated exceptions</b> - the only set-based writes on an <c>IAuditable</c>
/// entity, each with its trail elsewhere. A new one must be added here with its reason, or written
/// through tracked entities instead (as <c>SetPreferredSupplier</c> now is):
/// </para>
/// <list type="bullet">
/// <item><c>FinancialAccount.Balance</c> - <c>MoneyLedgerEngine.PostAsync</c>'s conditional update; the
/// insert-only <c>fin.MoneyLedger</c> row written in the same transaction is the trail.</item>
/// <item><c>UserPermissionOverride</c> - <c>KitchenRoleSeeder</c>'s one-time <c>Seed.CostingCleanupV1</c>
/// delete of two removed permission names; the per-table counts are recorded in that marker's
/// description.</item>
/// <item><c>UserPermissionOverride</c> (and role/user claims, not auditable) - <c>InventoryRoleSeeder</c>'s one-time
/// <c>Seed.NeedsCleanupV1</c> (BS-A1) and <c>Seed.InventorySimplifyV1</c> (INV2-S6) deletes of removed permission names;
/// the counts (and, for INV2, every deny carried to a new name) are recorded in each marker's description.</item>
/// <item><c>PartyAccount</c> (PTY) - <c>PartyAccounts.EnsureAsync</c>'s raw <c>INSERT … ON CONFLICT DO NOTHING</c>, which
/// opens a party's account on its first money movement without racing a second opener; the account's first
/// <c>fin.PartyLedger</c> row (insert-only, same transaction) is the trail.</item>
/// </list>
/// </summary>
public interface IAuditable { }
