# Prompts for Claude Code: distribution by supplier/donor (DS)

The plan is **`docs/DIST-BY-SOURCE-PLAN.md`**, already saved in both repos' `docs/` folders. If a prompt and the plan file disagree, the plan file wins.

Run them in order:
1. **Prompt A** in the API repo, after B1.3.
2. **Prompt B** in the web repo, after M9.5.
3. The owner merges the API, then pushes the web.

---

## Prompt A: API repo (`accosiation_api`), session DS-A

You are on `web-support-b1`, after the B1.3 commit.

**Read before any code:**
- `docs/DIST-BY-SOURCE-PLAN.md` §1–2;
- `CLAUDE.md` (Inventory sections and the INV-FIX-7 notes);
- `Distribution.cs`, `AddDistributionItem.cs`, `ConfirmDistribution.cs` (the R2 re-allocation block), `UpdateDistributionHeader.cs`, `BatchResolver.cs`, `ReturnItems.cs` (the existing supplier-batch filter), `WarehouseScopeGuard.cs` and `Suppliers.Contracts.ISupplierDirectory`.

**Owner decisions** (don't re-ask):
- the source is **optional** (Any = today's FEFO);
- unattributed stock is the **Association** source;
- **beneficiary distributions only**.

**Implement A1–A13 exactly:**
- the `DistributionSource` enum;
- `Source` + `SourceSupplierId` on `Distribution`, with the invariant;
- a byte conversion, default `Any`, and the migration;
- additive contract fields;
- the `sources` and `available-stock` reads, gated `Distributions.View` and scope-guarded;
- one `DistributionSourceFilter`, used in add-line (FEFO and override), confirm re-allocation, and a **new** header-change re-allocation;
- `DistributionReallocator`, extracted from Confirm so the grouping logic isn't duplicated;
- the new 409 codes with ar/en resx.

**Constraints:**
- no new permissions, catalog 153, role counts unchanged;
- no AMS0002 pragma unless it's justified in CLAUDE.md;
- nothing outside beneficiary distributions changes;
- test data is KPROOF, UTF-8 from a file or node; never delete.

**Proofs:** all 11 in plan §2.4, live (request, response and psql), including proof 2, where the source rule **beats FEFO** (B's batch is used although A's expires first), and the Storekeeper scope check. Add a `## DS-A` PROGRESS entry and a `### DS corrections` note in CLAUDE.md.

Commit `DS-A: beneficiary distribution by supplier/donor source`. Don't push or merge. Report the proofs and anything that disagreed with the plan.

---

## Prompt B: web repo (`association_web`), session DS-W

You are on `master` after M9.5. The API is `web-support-b1` including DS-A, on `:5280`.

**Read before any code:**
- `docs/DIST-BY-SOURCE-PLAN.md` §1 and §3;
- the DS-A contracts and endpoints in `../accosiation_api` (read them from source, never guess);
- `features/inventory/distributions/**` and `data/inventory/distributions-api.service.ts`.

**Implement W1–W6:**
- the models and client (`sources`, `availableStock`);
- the create form's source radio and supplier select (from `sources`, with available quantity; the Association option only when it exists);
- the drawer header source display and Draft source/warehouse change, with the re-allocation note and 409 display;
- add-line product options summed from `availableStock`, with override-batch rows from the same call;
- a "المصدر" column in the list and in the beneficiary drawer history;
- the prototype is already v3.2 (source field in the `dst` view): build the pages from it.

**Rules:**
- the M9 rules still apply: operable scope, `canOperateWarehouse` on write buttons, names from `ReferenceStore`, `todayCairo()`, `allowsFractions` steps, and `?open=` drawers;
- prove everything **live as the Storekeeper** through the real `/login`, with zero 403s and zero GUIDs;
- credentials never saved to a file;
- KPROOF UTF-8 data only; never delete.

**Proofs:** plan §3 list. **Gate:**
- `ng lint` and `ng build --configuration production` clean;
- responsive sweep of the touched pages;
- `/employees`, `/leaves` and `/roles` still work.

Add a `## DS-W` PROGRESS entry and commit `DS-W: distribute by supplier/donor source`. Don't push. Report what changed, the proofs and anything blocked.
