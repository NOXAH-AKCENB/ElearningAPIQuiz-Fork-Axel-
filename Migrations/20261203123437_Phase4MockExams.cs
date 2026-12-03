using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase4MockExams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MockExams",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    ExamType = table.Column<int>(type: "INTEGER", nullable: false),
                    LevelId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SerieId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PassMark = table.Column<float>(type: "REAL", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MockExams", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MockExams_Levels_LevelId",
                        column: x => x.LevelId,
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MockExams_Series_SerieId",
                        column: x => x.SerieId,
                        principalTable: "Series",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MockExamAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    StudentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MockExamId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Average20 = table.Column<float>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MockExamAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MockExamAttempts_MockExams_MockExamId",
                        column: x => x.MockExamId,
                        principalTable: "MockExams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MockExamParts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    MockExamId = table.Column<Guid>(type: "TEXT", nullable: false),
                    QuizId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Coefficient = table.Column<float>(type: "REAL", nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MockExamParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MockExamParts_MockExams_MockExamId",
                        column: x => x.MockExamId,
                        principalTable: "MockExams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MockExamParts_Quizzes_QuizId",
                        column: x => x.QuizId,
                        principalTable: "Quizzes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MockExamPartResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AttemptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PartId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ScoreId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Score20 = table.Column<float>(type: "REAL", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MockExamPartResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MockExamPartResults_MockExamAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "MockExamAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MockExamPartResults_MockExamParts_PartId",
                        column: x => x.PartId,
                        principalTable: "MockExamParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MockExamAttempts_MockExamId",
                table: "MockExamAttempts",
                column: "MockExamId");

            migrationBuilder.CreateIndex(
                name: "IX_MockExamAttempts_StudentId_MockExamId_StartedAt",
                table: "MockExamAttempts",
                columns: new[] { "StudentId", "MockExamId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MockExamPartResults_AttemptId_PartId",
                table: "MockExamPartResults",
                columns: new[] { "AttemptId", "PartId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockExamPartResults_PartId",
                table: "MockExamPartResults",
                column: "PartId");

            migrationBuilder.CreateIndex(
                name: "IX_MockExamParts_MockExamId_QuizId",
                table: "MockExamParts",
                columns: new[] { "MockExamId", "QuizId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockExamParts_QuizId",
                table: "MockExamParts",
                column: "QuizId");

            migrationBuilder.CreateIndex(
                name: "IX_MockExams_LevelId_SerieId_Title",
                table: "MockExams",
                columns: new[] { "LevelId", "SerieId", "Title" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MockExams_SerieId",
                table: "MockExams",
                column: "SerieId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MockExamPartResults");

            migrationBuilder.DropTable(
                name: "MockExamAttempts");

            migrationBuilder.DropTable(
                name: "MockExamParts");

            migrationBuilder.DropTable(
                name: "MockExams");
        }
    }
}
