using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <summary>association_docs#223: the name of each family an order paid, as it was that day. Old rows stay without one.</summary>
public partial class _20261227170450_ProgramPayees : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            name: "NameAr",
            schema: "fin",
            table: "TransactionFamilies",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(
            name: "NameAr",
            schema: "fin",
            table: "TransactionFamilies");
}
