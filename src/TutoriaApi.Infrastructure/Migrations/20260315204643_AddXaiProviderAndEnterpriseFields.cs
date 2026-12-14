using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddXaiProviderAndEnterpriseFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AIModels_Provider",
                table: "AIModels");

            migrationBuilder.AddColumn<string>(
                name: "CustomStripePriceId",
                table: "Subscriptions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            // SeedEssentialData inserted two Groq models; groq leaves the allowed providers here, so a
            // fresh database (integration tests, a new environment) failed this constraint. Databases that
            // already ran this migration are not affected (it never runs twice).
            migrationBuilder.Sql("DELETE FROM \"AIModels\" WHERE \"Provider\" = 'groq' AND NOT EXISTS (SELECT 1 FROM \"Modules\" m WHERE m.\"AIModelId\" = \"AIModels\".\"Id\");");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AIModels_Provider",
                table: "AIModels",
                sql: "\"Provider\" IN ('openai', 'anthropic', 'bedrock', 'deepseek', 'gemini', 'xai')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AIModels_Provider",
                table: "AIModels");

            migrationBuilder.DropColumn(
                name: "CustomStripePriceId",
                table: "Subscriptions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AIModels_Provider",
                table: "AIModels",
                sql: "\"Provider\" IN ('openai', 'anthropic', 'bedrock', 'deepseek', 'gemini', 'groq')");
        }
    }
}
