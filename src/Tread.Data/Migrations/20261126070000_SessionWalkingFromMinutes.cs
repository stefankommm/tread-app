using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tread.Data.Migrations
{
    /// <summary>
    /// The walking time of walks recorded before walking time was stored. <see cref="WalkingTime"/> gave such a walk its
    /// whole belt time, but each of its minutes only the minutes with steps, so the day said "2:17 h walked" and its only
    /// walk "2 h 21 min". A walk's walking time is the sum of its minutes' (as the recorder keeps it for every new walk):
    /// a walk whose stored time is above that sum is set to it. Data only; the schema does not change.
    /// </summary>
    [DbContext(typeof(TreadDbContext))]
    [Migration("20261126070000_SessionWalkingFromMinutes")]
    public partial class SessionWalkingFromMinutes : Migration
    {
        private const string MinutesWalked =
            "(SELECT SUM(m.WalkingSeconds) FROM Sample m WHERE m.SessionId = Session.Id AND m.Metric = 'steps' AND m.WalkingSeconds IS NOT NULL)";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"UPDATE Session SET WalkingSeconds = {MinutesWalked} WHERE {MinutesWalked} IS NOT NULL AND WalkingSeconds > {MinutesWalked} + 0.5;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the larger figure was the mistake.
        }
    }
}
