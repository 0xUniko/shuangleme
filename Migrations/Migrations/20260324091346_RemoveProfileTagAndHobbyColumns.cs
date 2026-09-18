using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RemoveProfileTagAndHobbyColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "hobbies_json",
                table: "user_profiles");

            migrationBuilder.DropColumn(
                name: "tags_json",
                table: "user_profiles");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "hobbies_json",
                table: "user_profiles",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "tags_json",
                table: "user_profiles",
                type: "text[]",
                nullable: true);
        }
    }
}
