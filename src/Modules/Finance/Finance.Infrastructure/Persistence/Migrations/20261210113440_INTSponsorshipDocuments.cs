using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class INTSponsorshipDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SourceSponsorshipDocumentId",
            schema: "fin",
            table: "FinancialTransactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "UX_FinancialTransactions_SourceSponsorshipDocumentId",
            schema: "fin",
            table: "FinancialTransactions",
            column: "SourceSponsorshipDocumentId",
            unique: true,
            filter: "\"SourceSponsorshipDocumentId\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_FinancialTransactions_SourceSponsorshipDocumentId",
            schema: "fin",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "SourceSponsorshipDocumentId",
            schema: "fin",
            table: "FinancialTransactions");
    }
}
