using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepoHealthMonitor.Api.Migrations
{
    /// <inheritdoc />
    public partial class IssueIgnoredAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "IgnoredAt",
                table: "Issues",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IgnoredAt",
                table: "Issues");
        }
    }
}
