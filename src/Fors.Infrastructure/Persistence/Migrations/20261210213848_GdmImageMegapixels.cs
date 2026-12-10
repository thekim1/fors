using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GdmImageMegapixels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "Megapixels",
                table: "UsageRecords",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "Megapixels",
                table: "UsageMonthlyTotals",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PerMegapixelUsd",
                table: "ModelPrices",
                type: "numeric(18,6)",
                precision: 18,
                scale: 6,
                nullable: false,
                defaultValue: 0m);

            // The retention function must know the new column before it runs; CREATE OR REPLACE keeps its owner/grant.
            migrationBuilder.Sql(RetentionStepFunction(includeMegapixels: true));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Remove the reference before dropping the column, or the function fails on its next run.
            migrationBuilder.Sql(RetentionStepFunction(includeMegapixels: false));

            migrationBuilder.DropColumn(
                name: "Megapixels",
                table: "UsageRecords");

            migrationBuilder.DropColumn(
                name: "Megapixels",
                table: "UsageMonthlyTotals");

            migrationBuilder.DropColumn(
                name: "PerMegapixelUsd",
                table: "ModelPrices");
        }

        /// <summary>
        /// The retention function after <c>GdmDocumentConversion</c>, with or without the Megapixels column.
        /// </summary>
        private static string RetentionStepFunction(bool includeMegapixels) => $$"""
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
                        "InputTokens", "CachedInputTokens", "OutputTokens", "AudioSeconds", "Pages"{{(includeMegapixels ? ", \"Megapixels\"" : "")}}, "CostUsd")
                    SELECT date_trunc('month', u."Timestamp" AT TIME ZONE 'Europe/Stockholm') AT TIME ZONE 'Europe/Stockholm',
                           u."VirtualKeyId", u."TeamId", u."DepartmentId", u."Endpoint", u."RequestedModel",
                           u."ProviderAccountId", u."ProviderName", u."ModelDeploymentId",
                           count(*), count(*) FILTER (WHERE u."Outcome" = 'Success'), COALESCE(sum(u."FallbackCount"), 0),
                           sum(u."InputTokens"), sum(u."CachedInputTokens"), sum(u."OutputTokens"),
                           sum(u."AudioSeconds"), sum(u."Pages"){{(includeMegapixels ? ", sum(u.\"Megapixels\")" : "")}}, sum(u."CostUsd")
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