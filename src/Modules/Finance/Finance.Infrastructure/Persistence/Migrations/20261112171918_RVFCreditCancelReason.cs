using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RVFCreditCancelReason : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<string>(
            name: "CancelReason",
            schema: "fin",
            table: "SponsorMonthCredits",
            type: "character varying(300)",
            maxLength: 300,
            nullable: true);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn(
            name: "CancelReason",
            schema: "fin",
            table: "SponsorMonthCredits");
}
