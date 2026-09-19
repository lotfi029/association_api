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
