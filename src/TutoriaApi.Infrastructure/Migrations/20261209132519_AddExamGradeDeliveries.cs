using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExamGradeDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "GradePushEnabled",
                table: "Universities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "GradePushSecretHint",
                table: "Universities",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GradePushSecretVersion",
                table: "Universities",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "GradePushUrl",
                table: "Universities",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AgsLineItemsUrl",
                table: "LtiContextMappings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AgsScopes",
                table: "LtiContextMappings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NrpsMembershipsUrl",
                table: "LtiContextMappings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ExamGradeDeliveries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ExamId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: false),
                    AttemptId = table.Column<int>(type: "integer", nullable: true),
                    Channel = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    LtiContextMappingId = table.Column<int>(type: "integer", nullable: true),
                    Event = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "pending"),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ResponseStatus = table.Column<int>(type: "integer", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamGradeDeliveries", x => x.Id);
                    table.CheckConstraint("CK_ExamGradeDeliveries_Channel", "\"Channel\" IN ('rest','lti')");
                    table.CheckConstraint("CK_ExamGradeDeliveries_Event", "\"Event\" IN ('released','withdrawn')");
                    table.CheckConstraint("CK_ExamGradeDeliveries_Status", "\"Status\" IN ('pending','sent','failed','skipped')");
                    table.ForeignKey(
                        name: "FK_ExamGradeDeliveries_Exams_ExamId",
                        column: x => x.ExamId,
                        principalTable: "Exams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamGradeDeliveries_ExamId_CreatedAt",
                table: "ExamGradeDeliveries",
                columns: new[] { "ExamId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamGradeDeliveries_Status_NextAttemptAt",
                table: "ExamGradeDeliveries",
                columns: new[] { "Status", "NextAttemptAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamGradeDeliveries");

            migrationBuilder.DropColumn(
                name: "GradePushEnabled",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "GradePushSecretHint",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "GradePushSecretVersion",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "GradePushUrl",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "AgsLineItemsUrl",
                table: "LtiContextMappings");

            migrationBuilder.DropColumn(
                name: "AgsScopes",
                table: "LtiContextMappings");

            migrationBuilder.DropColumn(
                name: "NrpsMembershipsUrl",
                table: "LtiContextMappings");
        }
    }
}
