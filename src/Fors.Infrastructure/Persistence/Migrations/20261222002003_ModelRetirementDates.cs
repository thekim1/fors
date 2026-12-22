using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ModelRetirementDates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "RetiresOnOverride",
                table: "ModelDeployments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "UpstreamRetiresOn",
                table: "ModelDeployments",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RetiresOnOverride",
                table: "ModelDeployments");

            migrationBuilder.DropColumn(
                name: "UpstreamRetiresOn",
                table: "ModelDeployments");
        }
    }
}
