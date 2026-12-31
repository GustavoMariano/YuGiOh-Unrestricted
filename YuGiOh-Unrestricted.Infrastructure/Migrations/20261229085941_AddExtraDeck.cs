using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YuGiOh_Unrestricted.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddExtraDeck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DeckCards_DeckId_CardId",
                table: "DeckCards");

            migrationBuilder.AddColumn<bool>(
                name: "IsExtra",
                table: "DeckCards",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_DeckCards_DeckId_CardId_IsExtra",
                table: "DeckCards",
                columns: new[] { "DeckId", "CardId", "IsExtra" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DeckCards_DeckId_CardId_IsExtra",
                table: "DeckCards");

            migrationBuilder.DropColumn(
                name: "IsExtra",
                table: "DeckCards");

            migrationBuilder.CreateIndex(
                name: "IX_DeckCards_DeckId_CardId",
                table: "DeckCards",
                columns: new[] { "DeckId", "CardId" },
                unique: true);
        }
    }
}
