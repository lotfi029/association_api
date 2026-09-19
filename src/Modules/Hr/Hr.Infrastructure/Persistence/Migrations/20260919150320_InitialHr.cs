using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Hr.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialHr : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "hr");

        // CLAUDE.md's answered question #3: deterministic ICU ar-EG collation for Arabic
        // name sorting/search that still supports LIKE/pattern-op indexes (a non-deterministic
        // collation would not). Created in "public" - always on the default search_path
        // regardless of which schema a connection defaults to - so every column below that
        // references the unqualified name "ar_eg_icu" resolves correctly. B1/B2 confirmed
        // this exact statement works on the postgres:17 image this project targets.
        migrationBuilder.Sql(
            "CREATE COLLATION IF NOT EXISTS public.ar_eg_icu (provider = icu, locale = 'ar-EG', deterministic = true);");

        migrationBuilder.CreateTable(
            name: "AspNetRoles",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NameAr = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                IsSystemRole = table.Column<bool>(type: "boolean", nullable: false),
                Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                NormalizedName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_AspNetRoles", x => x.Id));

        migrationBuilder.CreateTable(
            name: "contract_types",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_contract_types", x => x.Id));

        migrationBuilder.CreateTable(
            name: "departments",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                ManagerId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_departments", x => x.Id));

        migrationBuilder.CreateTable(
            name: "job_titles",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_job_titles", x => x.Id));

        migrationBuilder.CreateTable(
            name: "leave_types",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                NameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                NameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                IsPaid = table.Column<bool>(type: "boolean", nullable: false),
                RequiresApproval = table.Column<bool>(type: "boolean", nullable: false),
                AllowsHalfDay = table.Column<bool>(type: "boolean", nullable: false),
                AnnualBalanceDays = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_leave_types", x => x.Id));

        migrationBuilder.CreateTable(
            name: "settings",
            schema: "hr",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                ModifiedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_settings", x => x.Key));

        migrationBuilder.CreateTable(
            name: "AspNetRoleClaims",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                RoleId = table.Column<Guid>(type: "uuid", nullable: false),
                ClaimType = table.Column<string>(type: "text", nullable: true),
                ClaimValue = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "hr",
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUsers",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                FirstNameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                LastNameAr = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false, collation: "ar_eg_icu"),
                FirstNameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                LastNameEn = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                NationalId = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                JobTitleId = table.Column<int>(type: "integer", nullable: false),
                DepartmentId = table.Column<Guid>(type: "uuid", nullable: false),
                ContractTypeId = table.Column<int>(type: "integer", nullable: false),
                HireDate = table.Column<DateOnly>(type: "date", nullable: false),
                TerminationDate = table.Column<DateOnly>(type: "date", nullable: true),
                DateOfBirth = table.Column<DateOnly>(type: "date", nullable: true),
                EmploymentStatus = table.Column<byte>(type: "smallint", nullable: false),
                HasSystemAccess = table.Column<bool>(type: "boolean", nullable: false),
                MustChangePassword = table.Column<bool>(type: "boolean", nullable: false),
                LastLoginAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                PasswordChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                Address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                PasswordHash = table.Column<string>(type: "text", nullable: true),
                SecurityStamp = table.Column<string>(type: "text", nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "text", nullable: true),
                PhoneNumber = table.Column<string>(type: "text", nullable: true),
                PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetUsers_contract_types_ContractTypeId",
                    column: x => x.ContractTypeId,
                    principalSchema: "hr",
                    principalTable: "contract_types",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AspNetUsers_departments_DepartmentId",
                    column: x => x.DepartmentId,
                    principalSchema: "hr",
                    principalTable: "departments",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AspNetUsers_job_titles_JobTitleId",
                    column: x => x.JobTitleId,
                    principalSchema: "hr",
                    principalTable: "job_titles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserClaims",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                ClaimType = table.Column<string>(type: "text", nullable: true),
                ClaimValue = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserLogins",
            schema: "hr",
            columns: table => new
            {
                LoginProvider = table.Column<string>(type: "text", nullable: false),
                ProviderKey = table.Column<string>(type: "text", nullable: false),
                ProviderDisplayName = table.Column<string>(type: "text", nullable: true),
                UserId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                table.ForeignKey(
                    name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserRoles",
            schema: "hr",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                RoleId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "hr",
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserTokens",
            schema: "hr",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                LoginProvider = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                table.ForeignKey(
                    name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "leave_balances",
            schema: "hr",
            columns: table => new
            {
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                LeaveTypeId = table.Column<int>(type: "integer", nullable: false),
                Year = table.Column<short>(type: "smallint", nullable: false),
                EntitledDays = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                UsedDays = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_leave_balances", x => new { x.EmployeeId, x.LeaveTypeId, x.Year });
                table.ForeignKey(
                    name: "FK_leave_balances_AspNetUsers_EmployeeId",
                    column: x => x.EmployeeId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_leave_balances_leave_types_LeaveTypeId",
                    column: x => x.LeaveTypeId,
                    principalSchema: "hr",
                    principalTable: "leave_types",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "leaves",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                LeaveTypeId = table.Column<int>(type: "integer", nullable: false),
                StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                EndDate = table.Column<DateOnly>(type: "date", nullable: false),
                HalfDay = table.Column<byte>(type: "smallint", nullable: false),
                TotalDays = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                AttachmentFileId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<byte>(type: "smallint", nullable: false),
                RequestedBy = table.Column<Guid>(type: "uuid", nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                DecisionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                BalanceOverridden = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_leaves", x => x.Id);
                table.CheckConstraint("ck_leaves_decision", "\"Status\" NOT IN (2, 3) OR \"DecidedBy\" IS NOT NULL");
                table.CheckConstraint("ck_leaves_half_day", "\"HalfDay\" = 0 OR \"StartDate\" = \"EndDate\"");
                table.CheckConstraint("ck_leaves_range", "\"EndDate\" >= \"StartDate\"");
                table.CheckConstraint("ck_leaves_reject", "\"Status\" <> 3 OR \"DecisionReason\" IS NOT NULL");
                table.ForeignKey(
                    name: "FK_leaves_AspNetUsers_DecidedBy",
                    column: x => x.DecidedBy,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_leaves_AspNetUsers_EmployeeId",
                    column: x => x.EmployeeId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_leaves_AspNetUsers_RequestedBy",
                    column: x => x.RequestedBy,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_leaves_leave_types_LeaveTypeId",
                    column: x => x.LeaveTypeId,
                    principalSchema: "hr",
                    principalTable: "leave_types",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "password_history",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                PasswordHash = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_password_history", x => x.Id);
                table.ForeignKey(
                    name: "FK_password_history_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "refresh_tokens",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                TokenHash = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ReplacedByTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_refresh_tokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_refresh_tokens_AspNetUsers_EmployeeId",
                    column: x => x.EmployeeId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "user_permission_overrides",
            schema: "hr",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Permission = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                IsGranted = table.Column<bool>(type: "boolean", nullable: false),
                Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                GrantedById = table.Column<Guid>(type: "uuid", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ExpirySwept = table.Column<bool>(type: "boolean", nullable: false),
                IsActive = table.Column<bool>(type: "boolean", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_user_permission_overrides", x => x.Id);
                table.ForeignKey(
                    name: "FK_user_permission_overrides_AspNetUsers_GrantedById",
                    column: x => x.GrantedById,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_user_permission_overrides_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "leave_days",
            schema: "hr",
            columns: table => new
            {
                LeaveId = table.Column<Guid>(type: "uuid", nullable: false),
                LeaveDate = table.Column<DateOnly>(type: "date", nullable: false),
                EmployeeId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<byte>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_leave_days", x => new { x.LeaveId, x.LeaveDate });
                table.ForeignKey(
                    name: "FK_leave_days_AspNetUsers_EmployeeId",
                    column: x => x.EmployeeId,
                    principalSchema: "hr",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_leave_days_leaves_LeaveId",
                    column: x => x.LeaveId,
                    principalSchema: "hr",
                    principalTable: "leaves",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AspNetRoleClaims_RoleId",
            schema: "hr",
            table: "AspNetRoleClaims",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "RoleNameIndex",
            schema: "hr",
            table: "AspNetRoles",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserClaims_UserId",
            schema: "hr",
            table: "AspNetUserClaims",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserLogins_UserId",
            schema: "hr",
            table: "AspNetUserLogins",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserRoles_RoleId",
            schema: "hr",
            table: "AspNetUserRoles",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "EmailIndex",
            schema: "hr",
            table: "AspNetUsers",
            column: "NormalizedEmail");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_ContractTypeId",
            schema: "hr",
            table: "AspNetUsers",
            column: "ContractTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_DepartmentId",
            schema: "hr",
            table: "AspNetUsers",
            column: "DepartmentId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_EmployeeNumber",
            schema: "hr",
            table: "AspNetUsers",
            column: "EmployeeNumber",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_EmploymentStatus",
            schema: "hr",
            table: "AspNetUsers",
            column: "EmploymentStatus");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_JobTitleId",
            schema: "hr",
            table: "AspNetUsers",
            column: "JobTitleId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUsers_NationalId",
            schema: "hr",
            table: "AspNetUsers",
            column: "NationalId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UserNameIndex",
            schema: "hr",
            table: "AspNetUsers",
            column: "NormalizedUserName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_departments_Code",
            schema: "hr",
            table: "departments",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_departments_ManagerId",
            schema: "hr",
            table: "departments",
            column: "ManagerId");

        migrationBuilder.CreateIndex(
            name: "IX_leave_balances_LeaveTypeId",
            schema: "hr",
            table: "leave_balances",
            column: "LeaveTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_leave_days_EmployeeId_LeaveDate",
            schema: "hr",
            table: "leave_days",
            columns: new[] { "EmployeeId", "LeaveDate" },
            unique: true,
            filter: "\"Status\" IN (1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_leaves_DecidedBy",
            schema: "hr",
            table: "leaves",
            column: "DecidedBy");

        migrationBuilder.CreateIndex(
            name: "IX_leaves_EmployeeId",
            schema: "hr",
            table: "leaves",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_leaves_LeaveTypeId",
            schema: "hr",
            table: "leaves",
            column: "LeaveTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_leaves_RequestedBy",
            schema: "hr",
            table: "leaves",
            column: "RequestedBy");

        migrationBuilder.CreateIndex(
            name: "IX_leaves_Status",
            schema: "hr",
            table: "leaves",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_password_history_UserId",
            schema: "hr",
            table: "password_history",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_refresh_tokens_EmployeeId",
            schema: "hr",
            table: "refresh_tokens",
            column: "EmployeeId");

        migrationBuilder.CreateIndex(
            name: "IX_refresh_tokens_TokenHash",
            schema: "hr",
            table: "refresh_tokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_user_permission_overrides_GrantedById",
            schema: "hr",
            table: "user_permission_overrides",
            column: "GrantedById");

        migrationBuilder.CreateIndex(
            name: "IX_user_permission_overrides_UserId_Permission",
            schema: "hr",
            table: "user_permission_overrides",
            columns: new[] { "UserId", "Permission" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AspNetRoleClaims",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetUserClaims",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetUserLogins",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetUserRoles",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetUserTokens",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "leave_balances",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "leave_days",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "password_history",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "refresh_tokens",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "settings",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "user_permission_overrides",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetRoles",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "leaves",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "AspNetUsers",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "leave_types",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "contract_types",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "departments",
            schema: "hr");

        migrationBuilder.DropTable(
            name: "job_titles",
            schema: "hr");

        migrationBuilder.Sql("DROP COLLATION IF EXISTS public.ar_eg_icu;");
    }
}
