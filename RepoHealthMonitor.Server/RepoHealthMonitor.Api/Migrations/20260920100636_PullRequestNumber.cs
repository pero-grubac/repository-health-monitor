using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepoHealthMonitor.Api.Migrations
{
    /// <inheritdoc />
    public partial class PullRequestNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PullRequestNumber",
                table: "Issues",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PullRequestNumber",
                table: "Issues");
        }
    }
}
