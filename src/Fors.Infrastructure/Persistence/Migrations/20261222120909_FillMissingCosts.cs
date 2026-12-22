using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FillMissingCosts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Runs with the owner's rights, so the admin role can fill in a missing cost without UPDATE on usage records: a
            // cost that is not 0, and everything else about a request, stays as recorded.
            migrationBuilder.Sql(Function);
            migrationBuilder.Sql("""REVOKE ALL ON FUNCTION fors_fill_missing_costs(bigint[], numeric[]) FROM PUBLIC;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("""DROP FUNCTION IF EXISTS fors_fill_missing_costs(bigint[], numeric[]);""");

        /// <summary>Returns the ids it changed. NaN sorts above every number in Postgres, so the upper limit refuses it too.</summary>
        private const string Function = """
            CREATE FUNCTION fors_fill_missing_costs(ids bigint[], costs numeric[]) RETURNS SETOF bigint
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $func$
            DECLARE
                kept timestamptz;
            BEGIN
                IF COALESCE(cardinality(ids), 0) <> COALESCE(cardinality(costs), 0) OR cardinality(ids) > 10000 THEN
                    RAISE EXCEPTION 'fors_fill_missing_costs takes at most 10000 ids with one cost each';
                END IF;
                -- Waits for a running retention step: a month already in the monthly totals is not changed.
                SELECT "UsageRetainedFrom" INTO kept FROM "GatewaySettings" WHERE "Id" = 1 FOR SHARE;
                RETURN QUERY
                    UPDATE "UsageRecords" u SET "CostUsd" = v.cost
                    FROM unnest(ids, costs) AS v(id, cost)
                    WHERE u."Id" = v.id AND u."CostUsd" = 0 AND v.cost > 0 AND v.cost < 1000000
                      AND (kept IS NULL OR u."Timestamp" >= kept)
                    RETURNING u."Id";
            END
            $func$;
            """;
    }
}
