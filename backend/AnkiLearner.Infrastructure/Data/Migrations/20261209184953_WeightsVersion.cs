using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnkiLearner.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class WeightsVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 0 on purpose: every existing user's cards were scheduled with per-user or older
            // weights, so the after-startup run recalculates them once with the hardcoded set
            // (ADR-0019). New rows get the current version from the C# initializer.
            migrationBuilder.AddColumn<int>(
                name: "WeightsVersion",
                table: "UserSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WeightsVersion",
                table: "UserSettings");
        }
    }
}
