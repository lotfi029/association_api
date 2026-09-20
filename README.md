# Association HR + Identity API

.NET 10 modular monolith, PostgreSQL. Backend only. Ported from the Association WPF app
(`D:\Freelance\Association\repos\WBF`) using the architecture of
`D:\Elzanfaly\Repositories\dms-modular`.

See `CLAUDE.md` for the rules and `HR-IDENTITY-MODULE-PLAN.md` for the scope and session plan.
Progress is tracked in `PROGRESS.md`.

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
