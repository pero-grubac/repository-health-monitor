using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepoHealthMonitor.Api.Migrations
{
    /// <inheritdoc />
    public partial class PrivateRepositories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Repositories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Repositories_PrivateIsNeverShared",
                table: "Repositories",
                sql: "NOT \"IsPrivate\" OR (NOT \"IsPublic\" AND NOT \"IsFriendVisible\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Repositories_PrivateIsNeverShared",
                table: "Repositories");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Repositories");
        }
    }
}
