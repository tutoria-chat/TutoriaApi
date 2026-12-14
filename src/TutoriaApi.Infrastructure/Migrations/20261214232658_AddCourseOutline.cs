using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseOutline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Modules_CourseId",
                table: "Modules");

            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "Modules",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Keep today's display order (name, then id) as the starting outline of every course.
            migrationBuilder.Sql("""
                UPDATE "Modules" AS m
                SET "Position" = ordered.rn
                FROM (
                    SELECT "Id", ROW_NUMBER() OVER (PARTITION BY "CourseId" ORDER BY "Name", "Id") - 1 AS rn
                    FROM "Modules"
                ) AS ordered
                WHERE m."Id" = ordered."Id";
                """);

            migrationBuilder.AddColumn<string>(
                name: "AssistantInstructions",
                table: "Courses",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ModuleId",
                table: "Assignments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Modules_CourseId_Position",
                table: "Modules",
                columns: new[] { "CourseId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_Assignments_ModuleId",
                table: "Assignments",
                column: "ModuleId");

            migrationBuilder.AddForeignKey(
                name: "FK_Assignments_Modules_ModuleId",
                table: "Assignments",
                column: "ModuleId",
                principalTable: "Modules",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Assignments_Modules_ModuleId",
                table: "Assignments");

            migrationBuilder.DropIndex(
                name: "IX_Modules_CourseId_Position",
                table: "Modules");

            migrationBuilder.DropIndex(
                name: "IX_Assignments_ModuleId",
                table: "Assignments");

            migrationBuilder.DropColumn(
                name: "Position",
                table: "Modules");

            migrationBuilder.DropColumn(
                name: "AssistantInstructions",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "ModuleId",
                table: "Assignments");

            migrationBuilder.CreateIndex(
                name: "IX_Modules_CourseId",
                table: "Modules",
                column: "CourseId");
        }
    }
}
