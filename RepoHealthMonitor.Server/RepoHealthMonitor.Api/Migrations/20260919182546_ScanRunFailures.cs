using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepoHealthMonitor.Api.Migrations
{
    /// <inheritdoc />
    public partial class ScanRunFailures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "ScanRuns",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesFailed",
                table: "ScanRuns",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "ScanRuns");

            migrationBuilder.DropColumn(
                name: "RepositoriesFailed",
                table: "ScanRuns");
        }
    }
}
