# Association HR + Identity + Inventory + Kitchen + Finance API

.NET 10 modular monolith, PostgreSQL. Backend only. Ported from the Association WPF app
(`D:\Freelance\Association\repos\WBF`) using the architecture of
`D:\Elzanfaly\Repositories\dms-modular`. Kitchen (`kit` schema) and Finance (`fin` schema) have
no WPF source - they are specified fresh in `D:\Freelance\Association\docs\KITCHEN-MODULE-PLAN.md`
and `FINANCE-MODULE-PLAN.md`.

See `CLAUDE.md` for the rules, `HR-IDENTITY-MODULE-PLAN.md` for Hr's own scope and session plan,
`D:\Freelance\Association\docs\INVENTORY-MODULE-PLAN.md` for Inventory's (N0-N9),
`D:\Freelance\Association\docs\SUPPLIERS-BENEFICIARIES-SPLIT-PLAN.md` for the Suppliers/
Beneficiaries extraction, and `D:\Freelance\Association\docs\KITCHEN-MODULE-PLAN.md` for Kitchen's
(K0-K10) and `FINANCE-MODULE-PLAN.md` for Finance's (F0-F9, executed as
`docs/FINANCE-EXEC-PLAN.md`; the deploy runbook is `docs/FINANCE-DEPLOY.md`, the tables and ERD are
`FINANCE-TABLES.md` and `FINANCE-ERD.md` in the same external docs folder). Progress is tracked in
`PROGRESS.md`.

## Modules

Six modules, one database, one schema each:

```
src/
  BuildingBlocks/            shared CQRS/Result/permission-registry plumbing
  BuildingBlocks.Web/        shared web plumbing - localization, files, auth infrastructure
  SharedKernel/              Entity/Error/Result base types, EgyptianNationalId/Gender (§N0.2)
  Ams.Analyzers/             AMS0001/AMS0002 Roslyn analyzers
  Modules/
    Hr/                      schema `hr` - HR + Identity (Association's own D4)
      Hr.Contracts/
      Hr.Domain/
      Hr.Infrastructure/
      Hr.Application/
    Inventory/                schema `inv` - warehouses, stock entries (receipt/issue/transfer +
                               purpose) and stock counts since INV2, lending, POs, reports
                               (N0-N9, INV-FIX-0..5, INV-FIX-7a/7b, INV2; the old documents
                               are history in schema `inv_legacy`)
      Inventory.Contracts/
      Inventory.Domain/
      Inventory.Infrastructure/
      Inventory.Application/
    Suppliers/                schema `sup` - suppliers and the supplier/product catalogue,
                               extracted from Inventory (split-sup-ben)
      Suppliers.Contracts/
      Suppliers.Domain/
      Suppliers.Infrastructure/
      Suppliers.Application/
    Beneficiaries/             schema `ben` - beneficiaries and their needs, extracted from
                               Inventory (split-sup-ben)
      Beneficiaries.Contracts/
      Beneficiaries.Domain/
      Beneficiaries.Infrastructure/
      Beneficiaries.Application/
    Kitchen/                   schema `kit` - kitchens, material requests/issues/returns,
                               recipes, production planning and orders, meal distributions,
                               waste, reports (K0-K10, no WPF source)
      Kitchen.Contracts/
      Kitchen.Domain/
      Kitchen.Infrastructure/
      Kitchen.Application/
    Finance/                   schema `fin` - funds, cash and bank accounts, the insert-only money
                               ledger, income/expense/transfer documents with maker-checker
                               approval and reversal, sponsorships (kafala), reconciliation with a
                               period lock, reports, and the vendor-receipt integration with
                               Inventory (F0-F9, no WPF source)
      Finance.Contracts/
      Finance.Domain/
      Finance.Infrastructure/
      Finance.Application/
  Api/                       composition root, every module wired in Program.cs
```

Four projects per module (`Contracts`/`Domain`/`Infrastructure`/`Application`), never three - the
same shape every module follows.

**Three promotions from `Hr` to shared code, made at Inventory's own N0** (so a second module
never needed a second implementation of something already correct in the first):
`IPermissionSource`/`IPermissionRegistry`/`PermissionDefinition` (`BuildingBlocks/Access/`, now
pull-based DI aggregation, not WBF's own push-based reflection scan);
`EgyptianNationalId`/`NationalIdInfo`/`Gender` (`SharedKernel/` - Inventory's own beneficiary
date-of-birth derivation, FR-BEN-005, needs the identical parser Hr already had); `IFileStorage`
(`BuildingBlocks.Web/Files/`, generalized to take `module`/`entity`/`id` segments instead of
Hr's own hardcoded `"HR"`/`"Employee"` literals, before the interface was ever extracted around
it - Inventory's own distribution proof-of-receipt, N7, is its second real consumer).

**The one intentional cross-module FK divergence**: Inventory references Hr's `Employee` (every
`EmployeeId` column on a Warehouse keeper, a receipt's receiving employee, a distribution's
issuing employee, and so on) as a bare, unconstrained `Guid` - no foreign key, no navigation
property, no `Hr.Domain` reference of any kind (FR-INT-INV-001, confirmed at N1). This is not an
oversight: `CLAUDE.md`'s own cross-module-reads rule is `Hr.Contracts`/`Inventory.Contracts`
interfaces only, and Inventory has no read-side need to join back to `Employee` for anything a
plain id can't already answer (every response that needs a name resolves it client-side, from a
separate Hr API call). A real FK would also create an ordering dependency between two migration
sets that this modular-monolith's own "one schema per module" rule is designed to avoid.

## Prerequisites

- .NET 10 SDK (`10.0.400`, see `global.json`)
- Docker, for the Postgres 17 database

## Getting started

```bash
docker compose up -d
dotnet build Ams.Modular.slnx -warnaserror
```

Three configuration values have no default and are deliberately not committed - a committed
signing key, database password, or seed password is a credential in the repository. The host
throws at startup with a clear message naming whichever one is missing.

```bash
dotnet user-secrets set "JwtSettings:Key" "<a long random value>" --project src/Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=<your local password>" --project src/Api
dotnet user-secrets set "AMS_SEED_ADMIN_PASSWORD" "<a strong password>" --project src/Api
```

`AMS_SEED_ADMIN_PASSWORD` is consumed by the admin-user seeder (H6) the first time it runs against
a database with no admin row yet - once an admin exists, a later boot with this unset does not
fail (see `AdminSeeder`'s own doc comment).

## Running the API

```bash
dotnet run --project src/Api
```

`/health` returns 200 once the host is up. In Development, `/scalar` serves the OpenAPI
reference.

## Production deploy

Docker on a Hostinger VPS: `docs/DEPLOY-HOSTINGER.md` (runbook) and `deploy/` (compose stack, `deploy.sh`,
`rollback.sh`, `checks.sh`, backups). Images are built by `.github/workflows/release.yml` and pushed to GHCR
(`ghcr.io/lotfi029/ams-api`, `ams-migrate`); the VPS only pulls. Never point the kproof or `cloud-*` scripts at it.
