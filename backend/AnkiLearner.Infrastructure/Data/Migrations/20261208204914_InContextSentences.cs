using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnkiLearner.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class InContextSentences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContextAttempts",
                table: "Words",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Hand-edited defaults: existing words start with no sentences. The app always writes
            // both columns, so the model needs no default of its own.
            migrationBuilder.AddColumn<List<string>>(
                name: "ContextForms",
                table: "Words",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "ContextStatus",
                table: "Words",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.CreateTable(
                name: "ContextSentences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WordId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sentence = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Answer = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    GapStart = table.Column<int>(type: "integer", nullable: false),
                    Accepted = table.Column<List<string>>(type: "text[]", nullable: false),
                    Form = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Translation = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    LastShownAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContextSentences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContextSentences_Words_WordId",
                        column: x => x.WordId,
                        principalTable: "Words",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContextSentences_WordId",
                table: "ContextSentences",
                column: "WordId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContextSentences");

            migrationBuilder.DropColumn(
                name: "ContextAttempts",
                table: "Words");

            migrationBuilder.DropColumn(
                name: "ContextForms",
                table: "Words");

            migrationBuilder.DropColumn(
                name: "ContextStatus",
                table: "Words");
        }
    }
}
