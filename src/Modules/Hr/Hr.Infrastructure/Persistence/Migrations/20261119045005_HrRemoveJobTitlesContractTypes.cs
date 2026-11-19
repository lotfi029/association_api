using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <summary>
/// HR-REDESIGN (2026-11): job titles and contract types are removed from the model (owner decision
/// D2). <c>hr.job_titles</c>, <c>hr.contract_types</c>, their rows, the two FKs and each
/// employee's stored <c>JobTitleId</c>/<c>ContractTypeId</c> all stay in the database (BR-007).
/// The only change is that both columns become nullable, so a new employee (whose insert no
/// longer names them) can be saved. Never "fix" this by adding the scaffolded DropTable /
/// DropColumn calls back. <c>Down</c> leaves the columns nullable: rows created after this
/// migration have no value to restore.
/// </summary>
public partial class HrRemoveJobTitlesContractTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""ALTER TABLE hr."AspNetUsers" ALTER COLUMN "JobTitleId" DROP NOT NULL;""");
        migrationBuilder.Sql("""ALTER TABLE hr."AspNetUsers" ALTER COLUMN "ContractTypeId" DROP NOT NULL;""");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
