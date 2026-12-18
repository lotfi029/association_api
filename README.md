# association_api

The backend of AMS (Association Management System): a .NET 10 modular monolith on PostgreSQL. The web client is
`lotfi029/association_web`.

**All documentation lives in [`lotfi029/association_docs`](https://github.com/lotfi029/association_docs)**: the
architecture, the database, one folder per module (overview, every route, every table, the web screens), development
setup, proofs and the production runbook. `CLAUDE.md` here keeps only the working rules in force.

## Quick start

```bash
docker compose up -d                                   # PostgreSQL on 127.0.0.1:5544
dotnet tool restore
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5544;Database=ams_modular;Username=postgres;Password=<local password>" --project src/Api
dotnet user-secrets set "JwtSettings:Key" "<a long random value>" --project src/Api
dotnet user-secrets set "AMS_SEED_ADMIN_PASSWORD" "<a strong password>" --project src/Api
dotnet build Ams.Modular.slnx -warnaserror
dotnet run --project src/Api
```

Details: `association_docs/operations/development.md`. Production: `association_docs/operations/deploy-hostinger.md`.

Code comments that cite an old plan (for example `docs/FINANCE-EXEC-PLAN.md` or `PROGRESS ## A1`) point to files kept
in the git history of `association_docs` (commit `66e2d8f`, folder `history/api/`).
