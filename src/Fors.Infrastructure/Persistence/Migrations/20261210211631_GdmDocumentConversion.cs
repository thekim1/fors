using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GdmDocumentConversion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "Pages",
                table: "UsageRecords",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "Pages",
                table: "UsageMonthlyTotals",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<decimal>(
                name: "PerPageUsd",
                table: "ModelPrices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            // The retention function must know the new column before it runs; CREATE OR REPLACE keeps its owner/grant.
            migrationBuilder.Sql(RetentionStepFunction(includePages: true));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Remove the reference before dropping the column, or the function fails on its next run.
            migrationBuilder.Sql(RetentionStepFunction(includePages: false));

            migrationBuilder.DropColumn(
                name: "Pages",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "Pages",
                table: "UsageMonthlyTotals");

            migrationBuilder.DropColumn(
                name: "PerPageUsd",
                table: "ModelPrices");
        }

        /// <summary>
        /// The current retention function (renamed to <c>fors_retention_step</c> by <c>ForsRename</c>), with or without
        /// the Pages column. CREATE OR REPLACE keeps the function's owner and grants (only the admin role may execute it).
        /// </summary>
        private static string RetentionStepFunction(bool includePages) => $$"""
            CREATE OR REPLACE FUNCTION fors_retention_step(batch_size integer) RETURNS bigint
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, pg_temp AS $func$
            DECLARE
                settings "GatewaySettings"%ROWTYPE;
                size integer := LEAST(GREATEST(COALESCE(batch_size, 1000), 1), 50000);
                cutoff timestamptz;
                removed bigint := 0;
                n bigint;
            BEGIN
                INSERT INTO "GatewaySettings" ("Id", "TrustedProxies", "AuditRetentionDays") VALUES (1, '{}', 365) ON CONFLICT ("Id") DO NOTHING;
                -- Also serialises concurrent runs (several admin API instances).
                SELECT * INTO settings FROM "GatewaySettings" WHERE "Id" = 1 FOR UPDATE;
                cutoff := date_trunc('month', (now() - make_interval(days => GREATEST(settings."UsageRetentionDays", 90))) AT TIME ZONE 'Europe/Stockholm')
                          AT TIME ZONE 'Europe/Stockholm';

                IF settings."UsageRetainedFrom" IS NULL OR settings."UsageRetainedFrom" < cutoff THEN
                    INSERT INTO "UsageMonthlyTotals" ("MonthStart", "VirtualKeyId", "TeamId", "DepartmentId", "Endpoint", "RequestedModel",
                        "ProviderAccountId", "ProviderName", "ModelDeploymentId", "Requests", "SuccessfulRequests", "Fallbacks",
                        "InputTokens", "CachedInputTokens", "OutputTokens", "AudioSeconds"{{(includePages ? ", \"Pages\"" : "")}}, "CostUsd")
                    SELECT date_trunc('month', u."Timestamp" AT TIME ZONE 'Europe/Stockholm') AT TIME ZONE 'Europe/Stockholm',
                           u."VirtualKeyId", u."TeamId", u."DepartmentId", u."Endpoint", u."RequestedModel",
                           u."ProviderAccountId", u."ProviderName", u."ModelDeploymentId",
                           count(*), count(*) FILTER (WHERE u."Outcome" = 'Success'), COALESCE(sum(u."FallbackCount"), 0),
                           sum(u."InputTokens"), sum(u."CachedInputTokens"), sum(u."OutputTokens"),
                           sum(u."AudioSeconds"){{(includePages ? ", sum(u.\"Pages\")" : "")}}, sum(u."CostUsd")
                    FROM "UsageRecords" u
                    WHERE u."Timestamp" < cutoff AND (settings."UsageRetainedFrom" IS NULL OR u."Timestamp" >= settings."UsageRetainedFrom")
                    GROUP BY 1, 2, 3, 4, 5, 6, 7, 8, 9;
                    UPDATE "GatewaySettings" SET "UsageRetainedFrom" = cutoff WHERE "Id" = 1;
                    settings."UsageRetainedFrom" := cutoff;
                END IF;

                -- Records before UsageRetainedFrom are already in the totals, and readers ignore them, so batches may lag.
                DELETE FROM "UsageRecords" WHERE ctid IN (
                    SELECT ctid FROM "UsageRecords" WHERE "Timestamp" < settings."UsageRetainedFrom" LIMIT size - removed);
                GET DIAGNOSTICS n = ROW_COUNT; removed := removed + n;
                IF removed >= size THEN RETURN removed; END IF;

                DELETE FROM "AuthFailures" WHERE ctid IN (
                    SELECT ctid FROM "AuthFailures" WHERE "LastSeen" < cutoff LIMIT size - removed);
                GET DIAGNOSTICS n = ROW_COUNT; removed := removed + n;
                IF removed >= size THEN RETURN removed; END IF;

                -- An alert of a period still running stops the gateway from raising the same threshold again.
                DELETE FROM "AlertEvents" WHERE ctid IN (
                    SELECT ctid FROM "AlertEvents" WHERE "Timestamp" < cutoff AND "PeriodStart" < now() - interval '13 months' LIMIT size - removed);
                GET DIAGNOSTICS n = ROW_COUNT; removed := removed + n;
                IF removed >= size THEN RETURN removed; END IF;

                IF settings."AuditRetentionDays" IS NOT NULL THEN
                    DELETE FROM "AuditLog" WHERE ctid IN (
                        SELECT ctid FROM "AuditLog" WHERE "Timestamp" < now() - make_interval(days => GREATEST(settings."AuditRetentionDays", 90))
                        LIMIT size - removed);
                    GET DIAGNOSTICS n = ROW_COUNT; removed := removed + n;
                END IF;

                RETURN removed;
            END
            $func$;
            """;
    }
}