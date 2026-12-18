using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YuGiOh_Unrestricted.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TrackDuelLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RuntimeStatus",
                table: "Matches",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE Matches DROP COLUMN RuntimeStatus;");
        }
    }
}
