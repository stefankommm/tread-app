using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tread.Data.Migrations
{
    /// <summary>
    /// Health Auto Export's samples were stored under an identifier made from their start and end, and the end comes
    /// from a guessed bucket width: the same bucket sent with another guess was stored twice. They are now identified
    /// by their start alone (<c>HealthAutoExportParser.BucketId</c>, "bucket:" and the start in unix milliseconds).
    /// Of a bucket stored twice, the one brought last is kept (the current hour grows between syncs); then the rest
    /// get the new identifier. Only rows with the old identifier are touched. The day totals are worked out again
    /// after any upgrade.
    /// </summary>
    public partial class HealthAutoExportBucketIds : Migration
    {
        private const string Provider = "'health-auto-export'";
        private const string OldId = "Metric || ':' || StartUtc || ':' || EndUtc";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                DELETE FROM Sample
                WHERE Provider = {Provider} AND ExternalId = {OldId}
                  AND EXISTS (
                    SELECT 1 FROM Sample AS later
                    WHERE later.Source = Sample.Source AND later.Provider = Sample.Provider AND later.Origin = Sample.Origin
                      AND later.Metric = Sample.Metric AND later.StartUtc = Sample.StartUtc
                      AND later.ExternalId = later.Metric || ':' || later.StartUtc || ':' || later.EndUtc
                      AND (COALESCE(later.BatchId, 0) > COALESCE(Sample.BatchId, 0)
                        OR (COALESCE(later.BatchId, 0) = COALESCE(Sample.BatchId, 0) AND later.Id > Sample.Id)));
                """);
            migrationBuilder.Sql($"""
                UPDATE Sample SET ExternalId = 'bucket:' || StartUtc
                WHERE Provider = {Provider} AND ExternalId = {OldId};
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                UPDATE Sample SET ExternalId = {OldId}
                WHERE Provider = {Provider} AND ExternalId = 'bucket:' || StartUtc;
                """);
        }
    }
}
