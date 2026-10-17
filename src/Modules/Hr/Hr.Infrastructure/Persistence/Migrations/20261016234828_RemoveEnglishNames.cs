using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class RemoveEnglishNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "hr",
            table: "job_titles");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "hr",
            table: "departments");

        migrationBuilder.DropColumn(
            name: "NameEn",
            schema: "hr",
            table: "contract_types");

        migrationBuilder.DropColumn(
            name: "FirstNameEn",
            schema: "hr",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "LastNameEn",
            schema: "hr",
            table: "AspNetUsers");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "hr",
            table: "job_titles",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "hr",
            table: "departments",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NameEn",
            schema: "hr",
            table: "contract_types",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FirstNameEn",
            schema: "hr",
            table: "AspNetUsers",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LastNameEn",
            schema: "hr",
            table: "AspNetUsers",
            type: "character varying(150)",
            maxLength: 150,
            nullable: true);
    }
}
