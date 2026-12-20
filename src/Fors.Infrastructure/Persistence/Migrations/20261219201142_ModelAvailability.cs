using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ModelAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "DisableUnlistedModels",
                table: "ProviderAccounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ModelsCheckError",
                table: "ProviderAccounts",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ModelsCheckedAt",
                table: "ProviderAccounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpstreamLastSeenAt",
                table: "ModelDeployments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UpstreamMissingAcknowledged",
                table: "ModelDeployments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpstreamMissingSince",
                table: "ModelDeployments",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DisableUnlistedModels",
                table: "ProviderAccounts");

            migrationBuilder.DropColumn(
                name: "ModelsCheckError",
                table: "ProviderAccounts");

            migrationBuilder.DropColumn(
                name: "ModelsCheckedAt",
                table: "ProviderAccounts");

            migrationBuilder.DropColumn(
                name: "UpstreamLastSeenAt",
                table: "ModelDeployments");

            migrationBuilder.DropColumn(
                name: "UpstreamMissingAcknowledged",
                table: "ModelDeployments");

            migrationBuilder.DropColumn(
                name: "UpstreamMissingSince",
                table: "ModelDeployments");
        }
    }
}
