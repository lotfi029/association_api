using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Inventory.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class N5NeedCancellationReason : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<string>(
            name: "CancellationReason",
            schema: "inv",
            table: "BeneficiaryNeeds",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "CancellationReason",
            schema: "inv",
            table: "BeneficiaryNeeds");
}
