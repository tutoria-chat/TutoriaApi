using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExamReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SentToBankAt",
                table: "ExamQuestions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SentToBankQuizId",
                table: "ExamQuestions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "ExamAttempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovedByUserId",
                table: "ExamAttempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinalScore",
                table: "ExamAttempts",
                type: "numeric(7,2)",
                precision: 7,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MaxScore",
                table: "ExamAttempts",
                type: "numeric(7,2)",
                precision: 7,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReleasedAt",
                table: "ExamAttempts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReleasedByUserId",
                table: "ExamAttempts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewStatus",
                table: "ExamAttempts",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "pending");

            migrationBuilder.AddColumn<string>(
                name: "ReviewerComment",
                table: "ExamAttempts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AiDraftAt",
                table: "ExamAnswers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AiDraftCount",
                table: "ExamAnswers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AiDraftJson",
                table: "ExamAnswers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAt",
                table: "ExamAnswers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByUserId",
                table: "ExamAnswers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReviewedPoints",
                table: "ExamAnswers",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewerComment",
                table: "ExamAnswers",
                type: "text",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ExamAttempts_ReviewStatus",
                table: "ExamAttempts",
                sql: "\"ReviewStatus\" IN ('pending','approved')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ExamAttempts_ReviewStatus",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "SentToBankAt",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "SentToBankQuizId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "FinalScore",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "MaxScore",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "ReleasedAt",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "ReleasedByUserId",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "ReviewStatus",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "ReviewerComment",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "AiDraftAt",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AiDraftCount",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "AiDraftJson",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "ReviewedPoints",
                table: "ExamAnswers");

            migrationBuilder.DropColumn(
                name: "ReviewerComment",
                table: "ExamAnswers");
        }
    }
}
