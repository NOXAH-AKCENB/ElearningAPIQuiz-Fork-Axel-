using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase14TeacherQuizzes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerTeacherId",
                table: "Quizzes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_OwnerTeacherId",
                table: "Quizzes",
                column: "OwnerTeacherId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Quizzes_OwnerTeacherId",
                table: "Quizzes");

            migrationBuilder.DropColumn(
                name: "OwnerTeacherId",
                table: "Quizzes");
        }
    }
}
