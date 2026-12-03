using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase4Series : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Chapters_LevelId_SubjectId_Name",
                table: "Chapters");

            migrationBuilder.AddColumn<Guid>(
                name: "SerieId",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SerieId",
                table: "Quizzes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SerieId",
                table: "Epreuves",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SerieId",
                table: "Chapters",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Series",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    Order = table.Column<int>(type: "INTEGER", nullable: false),
                    LevelId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Series", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Series_Levels_LevelId",
                        column: x => x.LevelId,
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_SerieId",
                table: "Students",
                column: "SerieId");

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_SerieId",
                table: "Quizzes",
                column: "SerieId");

            migrationBuilder.CreateIndex(
                name: "IX_Epreuves_SerieId",
                table: "Epreuves",
                column: "SerieId");

            migrationBuilder.CreateIndex(
                name: "IX_Chapters_LevelId_SubjectId_SerieId_Name",
                table: "Chapters",
                columns: new[] { "LevelId", "SubjectId", "SerieId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Chapters_SerieId",
                table: "Chapters",
                column: "SerieId");

            migrationBuilder.CreateIndex(
                name: "IX_Series_LevelId_Name",
                table: "Series",
                columns: new[] { "LevelId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Chapters_Series_SerieId",
                table: "Chapters",
                column: "SerieId",
                principalTable: "Series",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Epreuves_Series_SerieId",
                table: "Epreuves",
                column: "SerieId",
                principalTable: "Series",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Quizzes_Series_SerieId",
                table: "Quizzes",
                column: "SerieId",
                principalTable: "Series",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Students_Series_SerieId",
                table: "Students",
                column: "SerieId",
                principalTable: "Series",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Chapters_Series_SerieId",
                table: "Chapters");

            migrationBuilder.DropForeignKey(
                name: "FK_Epreuves_Series_SerieId",
                table: "Epreuves");

            migrationBuilder.DropForeignKey(
                name: "FK_Quizzes_Series_SerieId",
                table: "Quizzes");

            migrationBuilder.DropForeignKey(
                name: "FK_Students_Series_SerieId",
                table: "Students");

            migrationBuilder.DropTable(
                name: "Series");

            migrationBuilder.DropIndex(
                name: "IX_Students_SerieId",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Quizzes_SerieId",
                table: "Quizzes");

            migrationBuilder.DropIndex(
                name: "IX_Epreuves_SerieId",
                table: "Epreuves");

            migrationBuilder.DropIndex(
                name: "IX_Chapters_LevelId_SubjectId_SerieId_Name",
                table: "Chapters");

            migrationBuilder.DropIndex(
                name: "IX_Chapters_SerieId",
                table: "Chapters");

            migrationBuilder.DropColumn(
                name: "SerieId",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "SerieId",
                table: "Quizzes");

            migrationBuilder.DropColumn(
                name: "SerieId",
                table: "Epreuves");

            migrationBuilder.DropColumn(
                name: "SerieId",
                table: "Chapters");

            migrationBuilder.CreateIndex(
                name: "IX_Chapters_LevelId_SubjectId_Name",
                table: "Chapters",
                columns: new[] { "LevelId", "SubjectId", "Name" },
                unique: true);
        }
    }
}
