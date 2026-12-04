using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyChatMessageLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DailyChatMessageLimit",
                table: "Universities",
                type: "integer",
                nullable: false,
                defaultValue: 75);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Universities_DailyChatMessageLimit",
                table: "Universities",
                sql: "\"DailyChatMessageLimit\" BETWEEN 1 AND 1000");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Universities_DailyChatMessageLimit",
                table: "Universities");

            migrationBuilder.DropColumn(
                name: "DailyChatMessageLimit",
                table: "Universities");
        }
    }
}
