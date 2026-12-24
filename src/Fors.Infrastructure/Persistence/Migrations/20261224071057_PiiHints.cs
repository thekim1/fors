using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PiiHints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PiiHints",
                table: "UsageRecords",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PiiHints",
                table: "UsageRecords");
        }
    }
}
