using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class HrSecuritySessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "SessionId",
            schema: "hr",
            table: "refresh_tokens",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "SessionStartedAt",
            schema: "hr",
            table: "refresh_tokens",
            type: "timestamp with time zone",
            nullable: false,
            defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

        // SEC-3: each existing token becomes its own session that started when it was issued, and
        // every one still active is revoked - the refresh token now travels only in a cookie, so
        // the tokens browsers kept in localStorage are never presented again. Every user signs in
        // once after the deploy.
        migrationBuilder.Sql("""
            UPDATE hr.refresh_tokens
            SET "SessionId" = "Id", "SessionStartedAt" = "CreatedAtUtc";
            UPDATE hr.refresh_tokens SET "RevokedAt" = now() WHERE "RevokedAt" IS NULL;
            """);

        // SEC-3: failed sign-ins per client address (LoginThrottle). Not an EF entity - read and
        // written by one upsert statement.
        migrationBuilder.Sql("""
            CREATE TABLE hr.login_throttles (
                "Key" varchar(100) PRIMARY KEY,
                "Failures" integer NOT NULL,
                "WindowStartedAt" timestamp with time zone NOT NULL,
                "BlockedUntil" timestamp with time zone NULL
            );
            """);

        migrationBuilder.CreateIndex(
            name: "IX_refresh_tokens_SessionId",
            schema: "hr",
            table: "refresh_tokens",
            column: "SessionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS hr.login_throttles;");

        migrationBuilder.DropIndex(
            name: "IX_refresh_tokens_SessionId",
            schema: "hr",
            table: "refresh_tokens");

        migrationBuilder.DropColumn(
            name: "SessionId",
            schema: "hr",
            table: "refresh_tokens");

        migrationBuilder.DropColumn(
            name: "SessionStartedAt",
            schema: "hr",
            table: "refresh_tokens");
    }
}
