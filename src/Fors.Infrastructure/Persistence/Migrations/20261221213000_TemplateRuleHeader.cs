using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The shipped example rule "Opt in to the local model with a header" asked for a header with the name from before Fors;
    /// it now says x-fors-route, as docs/routing-rules.md does. Only the untouched example changes: editing or enabling it
    /// made it an ordinary rule, which clients may depend on.
    /// </summary>
    public partial class TemplateRuleHeader : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => Rename(migrationBuilder, "x-ume-route", "x-fors-route");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) => Rename(migrationBuilder, "x-fors-route", "x-ume-route");

        private static void Rename(MigrationBuilder migrationBuilder, string from, string to) =>
            migrationBuilder.Sql($"""
                UPDATE "RoutingRules"
                SET "Condition" = replace("Condition", '{from}', '{to}'), "Description" = replace("Description", '{from}', '{to}')
                WHERE "Id" = '0199d2a0-7e00-7000-8000-000000000002'::uuid AND "IsTemplate" AND "Condition" = 'headers["{from}"] == "local"';
                """);
    }
}
