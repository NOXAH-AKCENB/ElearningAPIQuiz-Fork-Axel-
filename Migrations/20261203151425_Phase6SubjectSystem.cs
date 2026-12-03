using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ElearningAPI.Migrations
{
    /// <inheritdoc />
    public partial class Phase6SubjectSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "System",
                table: "Subjects",
                type: "TEXT",
                maxLength: 2,
                nullable: false,
                defaultValue: "");
        
            // Matières connues du seed : rattachées à leur sous-système (les autres restent communes).
            migrationBuilder.Sql("UPDATE Subjects SET System = 'fr' WHERE System = '' AND Name IN ('Mathématiques','Français','Anglais','Physique-Chimie','SVT','Histoire-Géographie','Philosophie','Informatique','ECM','Espagnol','Allemand','Comptabilité','Chinois','Maths')");
            migrationBuilder.Sql("UPDATE Subjects SET System = 'en' WHERE System = '' AND Name IN ('English Language','Literature in English','Mathematics','Further Mathematics','Physics','Chemistry','Biology','Geography','History','Economics','Computer Science','ICT','Citizenship','Religious Studies','French')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "System",
                table: "Subjects");
        }
    }
}
