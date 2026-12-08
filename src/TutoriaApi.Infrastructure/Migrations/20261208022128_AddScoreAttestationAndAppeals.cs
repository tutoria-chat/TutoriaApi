using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddScoreAttestationAndAppeals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Universities_GradingMode",
                table: "Universities");

            migrationBuilder.AddColumn<string>(
                name: "ScoreAttestationJson",
                table: "Universities",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScoreAttestedAt",
                table: "Universities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScoreAttestedByUserId",
                table: "Universities",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AnswerReadAt",
                table: "ExamAnswers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AnswerReadByUserId",
                table: "ExamAnswers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SuggestedPoints",
                table: "ExamAnswers",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SuggestionDecision",
                table: "ExamAnswers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExamGradeAppeals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AttemptId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    QuestionId = table.Column<int>(type: "integer", nullable: true),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "open"),
                    Response = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    RespondedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RespondedByUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamGradeAppeals", x => x.Id);
                    table.CheckConstraint("CK_ExamGradeAppeals_Status", "\"Status\" IN ('open','answered')");
                    table.ForeignKey(
                        name: "FK_ExamGradeAppeals_ExamAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "ExamAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Universities_GradingMode",
                table: "Universities",
                sql: "\"GradingMode\" = 'feedback' OR (\"GradingMode\" = 'score' AND (\"InstitutionType\" = 'corporate' OR \"ScoreAttestedAt\" IS NOT NULL))");

            migrationBuilder.CreateIndex(
                name: "IX_ExamGradeAppeals_AttemptId_Status",
                table: "ExamGradeAppeals",
                columns: new[] { "AttemptId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamGradeAppeals");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Universities_GradingMode",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "ScoreAttestationJson",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "ScoreAttestedAt",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "ScoreAttestedByUserId",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "AnswerReadAt",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AnswerReadByUserId",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "SuggestedPoints",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "SuggestionDecision",
                table: "ExamAnswers");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Universities_GradingMode",
                table: "Universities",
                sql: "\"GradingMode\" = 'feedback' OR (\"GradingMode\" = 'score' AND \"InstitutionType\" = 'corporate')");
        }
    }
}
