using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
// FIX-2 (Part E): hand-edited, both bodies emptied. dotnet ef's own scaffolding generated a real
// AddColumn<uint>("xmin", ...)/DropColumn("xmin") pair here, which is wrong and was proven wrong
// by hand, not assumed correct from the plan's own "no migration needed under Npgsql" text:
// `ALTER TABLE hr.refresh_tokens ADD COLUMN xmin xid ...` against the real database fails with
// `ERROR: column name "xmin" conflicts with a system column name` - Postgres reserves "xmin" on
// every table already, so there is nothing to add or drop. This migration exists only so the EF
// model snapshot records the new shadow "xmin"/IsRowVersion() property
// (RefreshTokenConfiguration.cs) - without SOME migration, `dotnet ef migrations add` next
// session would keep re-proposing the same (wrong) AddColumn every time it diffed the model
// against the snapshot.
public partial class FIX2RefreshTokenXmin : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
