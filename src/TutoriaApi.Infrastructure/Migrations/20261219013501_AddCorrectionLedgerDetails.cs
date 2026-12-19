using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCorrectionLedgerDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StudentLabel",
                table: "CorrectionLedgers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CorrectionAnalyses_RequestRef",
                table: "CorrectionAnalyses",
                column: "RequestRef");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CorrectionAnalyses_RequestRef",
                table: "CorrectionAnalyses");

            migrationBuilder.DropColumn(
                name: "StudentLabel",
                table: "CorrectionLedgers");
        }
    }
}
