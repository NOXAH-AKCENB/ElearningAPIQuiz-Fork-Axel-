using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase2FreemiumAbonnements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BonusCorrections",
                table: "Students",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BonusQuizzes",
                table: "Students",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "LevelId",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferralCode",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReferredById",
                table: "Students",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SujetId",
                table: "Epreuves",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ReferralRewards",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReferrerId = table.Column<Guid>(type: "TEXT", nullable: false),
                    FilleulId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Type = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferralRewards", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResourceAccesses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ItemType = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ItemId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResourceAccesses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SubscriptionPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    DurationDays = table.Column<int>(type: "INTEGER", nullable: false),
                    Price = table.Column<int>(type: "INTEGER", nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubscriptionPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Subscriptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LevelId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StartsAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EndsAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    PaymentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Subscriptions_Levels_LevelId",
                        column: x => x.LevelId,
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PlanId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PlanName = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    DurationDays = table.Column<int>(type: "INTEGER", nullable: false),
                    LevelId = table.Column<Guid>(type: "TEXT", nullable: false),
                    BasePrice = table.Column<int>(type: "INTEGER", nullable: false),
                    Discount = table.Column<int>(type: "INTEGER", nullable: false),
                    Amount = table.Column<int>(type: "INTEGER", nullable: false),
                    Provider = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    TransId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    FinancialTransId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Medium = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Payments_Levels_LevelId",
                        column: x => x.LevelId,
                        principalTable: "Levels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Payments_SubscriptionPlans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "SubscriptionPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "SubscriptionPlans",
                columns: new[] { "Id", "Description", "DurationDays", "IsActive", "Name", "Order", "Price" },
                values: new object[,]
                {
                    { new Guid("8f1c2a10-0000-4000-8000-000000000001"), "30 jours d'accès illimité à ta filière", 30, true, "Pass Mensuel", 1, 1000 },
                    { new Guid("8f1c2a10-0000-4000-8000-000000000002"), "90 jours d'accès illimité à ta filière", 90, true, "Pass Trimestriel", 2, 2500 },
                    { new Guid("8f1c2a10-0000-4000-8000-000000000003"), "365 jours pour préparer ton examen sereinement", 365, true, "Pass Annuel / Examen", 3, 7500 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Students_ReferralCode",
                table: "Students",
                column: "ReferralCode",
                unique: true,
                filter: "[ReferralCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Epreuves_SujetId",
                table: "Epreuves",
                column: "SujetId",
                unique: true,
                filter: "[SujetId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_LevelId",
                table: "Payments",
                column: "LevelId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_PlanId",
                table: "Payments",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_TransId",
                table: "Payments",
                column: "TransId");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_UserId_CreatedAt",
                table: "Payments",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ReferralRewards_FilleulId_Type",
                table: "ReferralRewards",
                columns: new[] { "FilleulId", "Type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResourceAccesses_UserId_ItemType_ItemId",
                table: "ResourceAccesses",
                columns: new[] { "UserId", "ItemType", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_LevelId",
                table: "Subscriptions",
                column: "LevelId");

            migrationBuilder.CreateIndex(
                name: "IX_Subscriptions_UserId_LevelId_EndsAt",
                table: "Subscriptions",
                columns: new[] { "UserId", "LevelId", "EndsAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Epreuves_Epreuves_SujetId",
                table: "Epreuves",
                column: "SujetId",
                principalTable: "Epreuves",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Élèves de la phase 1 : retrouver la filière à partir de la classe saisie.
            // « Terminale D » → filière « Terminale » : la classe commence par le nom de la filière (le plus long l'emporte).
            var sqlite = migrationBuilder.ActiveProvider?.Contains("Sqlite") == true;
            migrationBuilder.Sql(sqlite
                ? @"UPDATE Students SET LevelId = (SELECT l.Id FROM Levels l
  WHERE LOWER(TRIM(Students.ClassName)) = LOWER(l.Name) OR LOWER(TRIM(Students.ClassName)) LIKE LOWER(l.Name) || ' %'
  ORDER BY LENGTH(l.Name) DESC LIMIT 1)
WHERE LevelId IS NULL AND ClassName IS NOT NULL AND TRIM(ClassName) <> ''"
                : @"UPDATE Students SET LevelId = (SELECT TOP 1 l.Id FROM Levels l
  WHERE LOWER(LTRIM(RTRIM(Students.ClassName))) = LOWER(l.Name) OR LOWER(LTRIM(RTRIM(Students.ClassName))) LIKE LOWER(l.Name) + ' %'
  ORDER BY LEN(l.Name) DESC)
WHERE LevelId IS NULL AND ClassName IS NOT NULL AND LTRIM(RTRIM(ClassName)) <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Epreuves_Epreuves_SujetId",
                table: "Epreuves");

            migrationBuilder.DropTable(
                name: "Payments");

            migrationBuilder.DropTable(
                name: "ReferralRewards");

            migrationBuilder.DropTable(
                name: "ResourceAccesses");

            migrationBuilder.DropTable(
                name: "Subscriptions");

            migrationBuilder.DropTable(
                name: "SubscriptionPlans");

            migrationBuilder.DropIndex(
                name: "IX_Students_ReferralCode",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Epreuves_SujetId",
                table: "Epreuves");

            migrationBuilder.DropColumn(
                name: "BonusCorrections",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "BonusQuizzes",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "LevelId",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "ReferralCode",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "ReferredById",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "SujetId",
                table: "Epreuves");
        }
    }
}
