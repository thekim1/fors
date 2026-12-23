using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KeyCreatorName : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreatedByName",
                table: "VirtualKeys",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            // The keys there are get the name the audit log last recorded for their creator; without one, only the id is known.
            migrationBuilder.Sql("""
                UPDATE "VirtualKeys" k SET "CreatedByName" = a."ActorName"
                FROM (SELECT DISTINCT ON ("Actor") "Actor", "ActorName" FROM "AuditLog"
                      WHERE "ActorName" IS NOT NULL ORDER BY "Actor", "Timestamp" DESC) a
                WHERE a."Actor" = k."CreatedBy";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedByName",
                table: "VirtualKeys");
        }
    }
}
