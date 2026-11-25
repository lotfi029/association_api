using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class OrganizationLetterhead : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "organization_logos",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Content = table.Column<byte[]>(type: "bytea", nullable: false),
                ContentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                UploadedBy = table.Column<Guid>(type: "uuid", nullable: false),
                UploadedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_organization_logos", x => x.Id));

        migrationBuilder.CreateTable(
            name: "organization_profile",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                NameLatin = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                MinistryAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                MinistryLatin = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                RegistrationNo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                RegistrationYear = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                Address = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                Phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                LogoId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_organization_profile", x => x.Id);
                table.ForeignKey(
                    name: "FK_organization_profile_organization_logos_LogoId",
                    column: x => x.LogoId,
                    principalSchema: "hr",
                    principalTable: "organization_logos",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_organization_profile_LogoId",
            schema: "hr",
            table: "organization_profile",
            column: "LogoId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "organization_profile",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "organization_logos",
            schema: "hr");
    }
}
