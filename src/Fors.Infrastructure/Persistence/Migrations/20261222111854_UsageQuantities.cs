using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UsageQuantities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "AudioInputTokens",
                table: "UsageRecords",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "AudioOutputTokens",
                table: "UsageRecords",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "CacheWriteInputTokens",
                table: "UsageRecords",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "Images",
                table: "UsageRecords",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "ReasoningTokens",
                table: "UsageRecords",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AudioInputTokens",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "AudioOutputTokens",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "CacheWriteInputTokens",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "Images",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "ReasoningTokens",
                table: "UsageRecords");
        }
    }
}
