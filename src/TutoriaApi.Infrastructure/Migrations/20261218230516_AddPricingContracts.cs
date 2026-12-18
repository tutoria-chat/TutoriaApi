using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPricingContracts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "PricingSimulationNumbers");

            migrationBuilder.CreateTable(
                name: "PricingSimulations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"PricingSimulationNumbers\"')"),
                    InstitutionName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    UniversityId = table.Column<int>(type: "integer", nullable: true),
                    InputsJson = table.Column<string>(type: "jsonb", nullable: false),
                    ResultsJson = table.Column<string>(type: "jsonb", nullable: false),
                    PricingVersion = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    SelectedScenariosJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedByName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricingSimulations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PricingSimulations_Universities_UniversityId",
                        column: x => x.UniversityId,
                        principalTable: "Universities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "StudentMonthlyChatUsages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Messages = table.Column<int>(type: "integer", nullable: false),
                    FirstMessageAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastMessageAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentMonthlyChatUsages", x => x.Id);
                    table.CheckConstraint("CK_StudentMonthlyChatUsages_Messages", "\"Messages\" >= 0");
                    table.ForeignKey(
                        name: "FK_StudentMonthlyChatUsages_Universities_UniversityId",
                        column: x => x.UniversityId,
                        principalTable: "Universities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UniversityContracts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    PricingMode = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ChatOnlyStudents = table.Column<int>(type: "integer", nullable: false),
                    BothStudents = table.Column<int>(type: "integer", nullable: false),
                    GradingOnlyStudents = table.Column<int>(type: "integer", nullable: false),
                    MessageLimitPerStudent = table.Column<int>(type: "integer", nullable: true),
                    MessageCapScope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "student"),
                    CorrectionsPerStudentPerYear = table.Column<int>(type: "integer", nullable: true),
                    LengthMonths = table.Column<int>(type: "integer", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PriceChatOnly = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    PriceBoth = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    PriceGradingOnly = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    MonthlyTotal = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    ContractTotal = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    SetupFee = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    ChargeSetup = table.Column<bool>(type: "boolean", nullable: false),
                    CorrectionsIncluded = table.Column<int>(type: "integer", nullable: true),
                    FormulaSnapshot = table.Column<string>(type: "jsonb", nullable: false),
                    ManualFields = table.Column<string>(type: "jsonb", nullable: false),
                    BelowMinimumConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    SetupOverrideConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    BillingNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "integer", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "integer", nullable: true),
                    EndedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndedByUserId = table.Column<int>(type: "integer", nullable: true),
                    EndReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UniversityContracts", x => x.Id);
                    table.CheckConstraint("CK_UniversityContracts_CapScope", "\"MessageCapScope\" IN ('student', 'institution')");
                    table.CheckConstraint("CK_UniversityContracts_Corrections", "\"CorrectionsPerStudentPerYear\" IS NULL OR \"CorrectionsPerStudentPerYear\" IN (16, 24, 32, 48, 60)");
                    table.CheckConstraint("CK_UniversityContracts_Length", "\"LengthMonths\" IN (6, 12)");
                    table.CheckConstraint("CK_UniversityContracts_MessageLimit", "\"MessageLimitPerStudent\" IS NULL OR \"MessageLimitPerStudent\" IN (50, 100, 200)");
                    table.CheckConstraint("CK_UniversityContracts_Mode", "\"PricingMode\" IN ('PerStudentUnlimited', 'Licensed')");
                    table.CheckConstraint("CK_UniversityContracts_Status", "\"Status\" IN ('active', 'ended')");
                    table.CheckConstraint("CK_UniversityContracts_Students", "\"ChatOnlyStudents\" >= 0 AND \"BothStudents\" >= 0 AND \"GradingOnlyStudents\" >= 0 AND \"ChatOnlyStudents\" + \"BothStudents\" + \"GradingOnlyStudents\" > 0");
                    table.ForeignKey(
                        name: "FK_UniversityContracts_Universities_UniversityId",
                        column: x => x.UniversityId,
                        principalTable: "Universities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContractTopUps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    ContractId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    PriceBRL = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    GrantedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractTopUps", x => x.Id);
                    table.CheckConstraint("CK_ContractTopUps_Positive", "\"Quantity\" >= 1 AND \"PriceBRL\" >= 0");
                    table.ForeignKey(
                        name: "FK_ContractTopUps_UniversityContracts_ContractId",
                        column: x => x.ContractId,
                        principalTable: "UniversityContracts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CorrectionLedgers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    ContractId = table.Column<int>(type: "integer", nullable: true),
                    Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    QuizOrExamKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AttemptKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Analyses = table.Column<int>(type: "integer", nullable: false),
                    UnitsConsumed = table.Column<int>(type: "integer", nullable: false),
                    FirstAnalysedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastAnalysedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResetCount = table.Column<int>(type: "integer", nullable: false),
                    LastResetAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastResetByUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorrectionLedgers", x => x.Id);
                    table.CheckConstraint("CK_CorrectionLedgers_Source", "\"Source\" IN ('moodle', 'dashboard', 'provas')");
                    table.CheckConstraint("CK_CorrectionLedgers_Units", "\"UnitsConsumed\" IN (0, 1) AND \"Analyses\" >= 0");
                    table.ForeignKey(
                        name: "FK_CorrectionLedgers_Universities_UniversityId",
                        column: x => x.UniversityId,
                        principalTable: "Universities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CorrectionLedgers_UniversityContracts_ContractId",
                        column: x => x.ContractId,
                        principalTable: "UniversityContracts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CorrectionAnalyses",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    LedgerId = table.Column<long>(type: "bigint", nullable: false),
                    AnswerKey = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    AnalysedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RequestedByUserId = table.Column<int>(type: "integer", nullable: true),
                    RequestRef = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorrectionAnalyses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CorrectionAnalyses_CorrectionLedgers_LedgerId",
                        column: x => x.LedgerId,
                        principalTable: "CorrectionLedgers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractTopUps_ContractId",
                table: "ContractTopUps",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_CorrectionAnalyses_LedgerId_AnswerKey_AnalysedAt",
                table: "CorrectionAnalyses",
                columns: new[] { "LedgerId", "AnswerKey", "AnalysedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CorrectionLedgers_ContractId",
                table: "CorrectionLedgers",
                column: "ContractId");

            migrationBuilder.CreateIndex(
                name: "IX_CorrectionLedgers_UniversityId_ContractId",
                table: "CorrectionLedgers",
                columns: new[] { "UniversityId", "ContractId" });

            migrationBuilder.CreateIndex(
                name: "IX_CorrectionLedgers_UniversityId_Source_QuizOrExamKey_Attempt~",
                table: "CorrectionLedgers",
                columns: new[] { "UniversityId", "Source", "QuizOrExamKey", "AttemptKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PricingSimulations_Number",
                table: "PricingSimulations",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PricingSimulations_UniversityId",
                table: "PricingSimulations",
                column: "UniversityId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentMonthlyChatUsages_UniversityId_Month",
                table: "StudentMonthlyChatUsages",
                columns: new[] { "UniversityId", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentMonthlyChatUsages_UserId_Month",
                table: "StudentMonthlyChatUsages",
                columns: new[] { "UserId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_UniversityContracts_OneActive",
                table: "UniversityContracts",
                column: "UniversityId",
                unique: true,
                filter: "\"Status\" = 'active'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractTopUps");

            migrationBuilder.DropTable(
                name: "CorrectionAnalyses");

            migrationBuilder.DropTable(
                name: "PricingSimulations");

            migrationBuilder.DropTable(
                name: "StudentMonthlyChatUsages");

            migrationBuilder.DropTable(
                name: "CorrectionLedgers");

            migrationBuilder.DropTable(
                name: "UniversityContracts");

            migrationBuilder.DropSequence(
                name: "PricingSimulationNumbers");
        }
    }
}
