using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Beneficiaries.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class BSRemoveNeeds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(
            name: "BeneficiaryNeeds",
            schema: "ben");

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BeneficiaryNeeds",
            schema: "ben",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                Frequency = table.Column<byte>(type: "smallint", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ProductId = table.Column<Guid>(type: "uuid", nullable: false),
                RequiredQuantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BeneficiaryNeeds", x => x.Id);
                table.ForeignKey(
                    name: "FK_BeneficiaryNeeds_Beneficiaries_BeneficiaryId",
                    column: x => x.BeneficiaryId,
                    principalSchema: "ben",
                    principalTable: "Beneficiaries",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BeneficiaryNeeds_BeneficiaryId_ProductId",
            schema: "ben",
            table: "BeneficiaryNeeds",
            columns: new[] { "BeneficiaryId", "ProductId" });

        migrationBuilder.CreateIndex(
            name: "IX_BeneficiaryNeeds_ProductId",
            schema: "ben",
            table: "BeneficiaryNeeds",
            column: "ProductId");
    }
}
