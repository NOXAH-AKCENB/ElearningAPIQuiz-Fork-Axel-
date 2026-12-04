using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase10SchoolTools : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ConsentAt",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsentNote",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DigestEnabled",
                table: "InstitutionAdmins",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastDigestAt",
                table: "InstitutionAdmins",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SchoolAuditLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstitutionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    Action = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    StudentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    StudentName = table.Column<string>(type: "TEXT", maxLength: 150, nullable: true),
                    Detail = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    At = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchoolAuditLogs", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SchoolAuditLogs");

            migrationBuilder.DropColumn(
                name: "ConsentAt",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "ConsentNote",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "DigestEnabled",
                table: "InstitutionAdmins");

            migrationBuilder.DropColumn(
                name: "LastDigestAt",
                table: "InstitutionAdmins");
        }
    }
}
