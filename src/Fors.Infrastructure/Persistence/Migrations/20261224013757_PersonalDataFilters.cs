using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalDataFilters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "PiiExceptions",
                table: "GatewaySettings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "ARRAY[]::text[]");

            migrationBuilder.AddColumn<string>(
                name: "PiiFilters",
                table: "GatewaySettings",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PiiExceptions",
                table: "GatewaySettings");

            migrationBuilder.DropColumn(
                name: "PiiFilters",
                table: "GatewaySettings");
        }
    }
}
