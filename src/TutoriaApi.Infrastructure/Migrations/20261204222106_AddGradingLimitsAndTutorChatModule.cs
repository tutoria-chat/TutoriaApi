using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGradingLimitsAndTutorChatModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GradingDailyReanalysisLimit",
                table: "Universities",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "GradingTotalReanalysisLimit",
                table: "Universities",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<bool>(
                name: "HasTutorChat",
                table: "Universities",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "CountsTowardLimit",
                table: "GradingJobs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ExternalQuizId",
                table: "GradingJobs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NewAnswers",
                table: "GradingJobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RepeatedAnswers",
                table: "GradingJobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GradingAnswerFingerprints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CourseId = table.Column<int>(type: "integer", nullable: false),
                    ExternalQuizId = table.Column<int>(type: "integer", nullable: false),
                    Hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradingAnswerFingerprints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GradingAnswerFingerprints_Courses_CourseId",
                        column: x => x.CourseId,
                        principalTable: "Courses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GradingExtraAllowances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UniversityId = table.Column<int>(type: "integer", nullable: false),
                    ExternalCourseId = table.Column<int>(type: "integer", nullable: false),
                    ExternalQuizId = table.Column<int>(type: "integer", nullable: false),
                    ExtraReanalyses = table.Column<int>(type: "integer", nullable: false),
                    PriceBRL = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    GrantedByUserId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradingExtraAllowances", x => x.Id);
                    table.CheckConstraint("CK_GradingExtraAllowances_Positive", "\"ExtraReanalyses\" >= 1 AND \"PriceBRL\" >= 0");
                    table.ForeignKey(
                        name: "FK_GradingExtraAllowances_Universities_UniversityId",
                        column: x => x.UniversityId,
                        principalTable: "Universities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Universities_GradingReanalysisLimits",
                table: "Universities",
                sql: "\"GradingDailyReanalysisLimit\" >= 1 AND \"GradingTotalReanalysisLimit\" >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_GradingJobs_CourseId_ExternalQuizId_CreatedAt",
                table: "GradingJobs",
                columns: new[] { "CourseId", "ExternalQuizId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GradingAnswerFingerprints_CourseId_ExternalQuizId_Hash",
                table: "GradingAnswerFingerprints",
                columns: new[] { "CourseId", "ExternalQuizId", "Hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GradingExtraAllowances_UniversityId_ExternalCourseId_Extern~",
                table: "GradingExtraAllowances",
                columns: new[] { "UniversityId", "ExternalCourseId", "ExternalQuizId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GradingAnswerFingerprints");

            migrationBuilder.DropTable(
                name: "GradingExtraAllowances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Universities_GradingReanalysisLimits",
                table: "Universities");

            migrationBuilder.DropIndex(
                name: "IX_GradingJobs_CourseId_ExternalQuizId_CreatedAt",
                table: "GradingJobs");

            migrationBuilder.DropColumn(
                name: "GradingDailyReanalysisLimit",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "GradingTotalReanalysisLimit",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "HasTutorChat",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "CountsTowardLimit",
                table: "GradingJobs");

            migrationBuilder.DropColumn(
                name: "ExternalQuizId",
                table: "GradingJobs");

            migrationBuilder.DropColumn(
                name: "NewAnswers",
                table: "GradingJobs");

            migrationBuilder.DropColumn(
                name: "RepeatedAnswers",
                table: "GradingJobs");
        }
    }
}
