using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnkiLearner.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class LegacySettingsDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The columns moved to Courses and stay one release for a rollback (AppDbContext).
            // Nothing writes them any more, so new settings rows take these, the old defaults.
            // KnownLanguages turns nullable only because EF won't leave a required collection to
            // the database default; the default still fills every row.
            migrationBuilder.AlterColumn<string>(
                name: "LearningLanguage",
                table: "UserSettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "da",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<List<string>>(
                name: "KnownLanguages",
                table: "UserSettings",
                type: "text[]",
                nullable: true,
                defaultValueSql: "'{en}'",
                oldClrType: typeof(List<string>),
                oldType: "text[]");

            migrationBuilder.AlterColumn<int>(
                name: "DailyNewLimit",
                table: "UserSettings",
                type: "integer",
                nullable: false,
                defaultValue: 20,
                oldClrType: typeof(int),
                oldType: "integer");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "LearningLanguage",
                table: "UserSettings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldDefaultValue: "da");

            migrationBuilder.AlterColumn<List<string>>(
                name: "KnownLanguages",
                table: "UserSettings",
                type: "text[]",
                nullable: false,
                oldClrType: typeof(List<string>),
                oldType: "text[]",
                oldNullable: true,
                oldDefaultValueSql: "'{en}'");

            migrationBuilder.AlterColumn<int>(
                name: "DailyNewLimit",
                table: "UserSettings",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 20);
        }
    }
}
