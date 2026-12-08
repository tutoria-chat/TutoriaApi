using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TutoriaApi.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddChatHistoryTokenSplit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Real token usage per chat message, for the cost dashboards (TokenCount stays the total).
            // tutoria-api and tutoria-worker keep a copy of this SQL in tests/postgres_tables.sql.
            migrationBuilder.Sql(AddColumns);
        }

        public const string AddColumns = """
            ALTER TABLE "ChatHistory" ADD COLUMN IF NOT EXISTS "InputTokens" integer;
            ALTER TABLE "ChatHistory" ADD COLUMN IF NOT EXISTS "OutputTokens" integer;
            ALTER TABLE "ChatHistory" ADD COLUMN IF NOT EXISTS "CachedTokens" integer;
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CachedTokens",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "InputTokens",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "OutputTokens",
                table: "ChatHistory");
        }
    }
}
