using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnkiLearner.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class Courses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Courses",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LanguageCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    KnownLanguages = table.Column<List<string>>(type: "text[]", nullable: false),
                    DailyNewLimit = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Courses", x => new { x.UserId, x.LanguageCode });
                    table.ForeignKey(
                        name: "FK_Courses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Hand-written data step (design record multi-language.md).
            // 1. Every user's settings become their primary course.
            migrationBuilder.Sql("""
                INSERT INTO "Courses" ("UserId", "LanguageCode", "KnownLanguages", "DailyNewLimit", "Position", "CreatedAt", "UpdatedAt")
                SELECT "UserId", "LearningLanguage", "KnownLanguages", "DailyNewLimit", 0, now(), now()
                FROM "UserSettings";
                """);

            // 2. Words left in another language by an earlier language switch (FR-S7) get a course
            //    of their own, so they stay reachable. Known languages: the primary's minus that
            //    language, or else the primary's learning language, a valid placeholder to edit.
            //    New-word limit: the default for a course added after the first.
            migrationBuilder.Sql("""
                INSERT INTO "Courses" ("UserId", "LanguageCode", "KnownLanguages", "DailyNewLimit", "Position", "CreatedAt", "UpdatedAt")
                SELECT w."UserId", w."LanguageCode",
                       CASE WHEN cardinality(array_remove(s."KnownLanguages", w."LanguageCode")) > 0
                            THEN array_remove(s."KnownLanguages", w."LanguageCode")
                            ELSE ARRAY[s."LearningLanguage"] END,
                       5,
                       ROW_NUMBER() OVER (PARTITION BY w."UserId" ORDER BY w."LanguageCode"),
                       now(), now()
                FROM (SELECT DISTINCT "UserId", "LanguageCode" FROM "Words") w
                JOIN "UserSettings" s ON s."UserId" = w."UserId"
                WHERE w."LanguageCode" <> s."LearningLanguage" AND w."LanguageCode" <> '';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Courses");
        }
    }
}
