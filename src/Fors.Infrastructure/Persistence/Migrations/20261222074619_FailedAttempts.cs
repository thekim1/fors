using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fors.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FailedAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CredentialChangedAt",
                table: "ProviderAccounts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FailedAttempts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FirstSeen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProviderAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ModelDeploymentId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpstreamModel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Cause = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    FollowedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FailedAttempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FailedAttempts_LastSeen",
                table: "FailedAttempts",
                column: "LastSeen");

            // Failed attempts are kept as long as the usage records they complete; CREATE OR REPLACE keeps the function's owner and grant.
            migrationBuilder.Sql(RetentionStepFunction(includeFailedAttempts: true));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Remove the reference before dropping the table, or the function fails on its next run.
            migrationBuilder.Sql(RetentionStepFunction(includeFailedAttempts: false));

            migrationBuilder.DropTable(
                name: "FailedAttempts");

            migrationBuilder.DropColumn(
                name: "CredentialChangedAt",
                table: "ProviderAccounts");
        }

        private const string DeleteFailedAttempts = """
            DELETE FROM "FailedAttempts" WHERE ctid IN (
                                SELECT ctid FROM "FailedAttempts" WHERE "LastSeen" < cutoff LIMIT size - removed);
                            GET DIAGNOSTICS n = ROW_COUNT; removed := removed + n;
                            IF removed >= size THEN RETURN removed; END IF;
            """;

        /// <summary>The retention function after <c>GdmImageMegapixels</c>, with or without the failed attempts.</summary>
        private static string RetentionStepFunction(bool includeFailedAttempts) => $$"""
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
                        "InputTokens", "CachedInputTokens", "OutputTokens", "AudioSeconds", "Pages", "Megapixels", "CostUsd")
                    SELECT date_trunc('month', u."Timestamp" AT TIME ZONE 'Europe/Stockholm') AT TIME ZONE 'Europe/Stockholm',
                           u."VirtualKeyId", u."TeamId", u."DepartmentId", u."Endpoint", u."RequestedModel",
                           u."ProviderAccountId", u."ProviderName", u."ModelDeploymentId",
                           count(*), count(*) FILTER (WHERE u."Outcome" = 'Success'), COALESCE(sum(u."FallbackCount"), 0),
                           sum(u."InputTokens"), sum(u."CachedInputTokens"), sum(u."OutputTokens"),
                           sum(u."AudioSeconds"), sum(u."Pages"), sum(u."Megapixels"), sum(u."CostUsd")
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
                {{(includeFailedAttempts ? DeleteFailedAttempts : "")}}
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
