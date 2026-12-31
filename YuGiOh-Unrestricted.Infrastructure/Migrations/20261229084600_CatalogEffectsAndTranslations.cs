using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YuGiOh_Unrestricted.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CatalogEffectsAndTranslations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DescriptionPt",
                table: "Cards",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasEffect",
                table: "Cards",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "NamePt",
                table: "Cards",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DescriptionPt",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "HasEffect",
                table: "Cards");

            migrationBuilder.DropColumn(
                name: "NamePt",
                table: "Cards");
        }
    }
}
