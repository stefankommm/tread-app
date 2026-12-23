using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tread.Data.Migrations
{
    /// <inheritdoc />
    public partial class WalkingTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "BatchId",
                table: "Session",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "Session",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Interruptions",
                table: "Session",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "PendingAt",
                table: "Session",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PendingDistanceKm",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PendingElapsedSeconds",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "PendingEnergyKcal",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PendingSteps",
                table: "Session",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "WalkingSeconds",
                table: "Session",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "WalkingSeconds",
                table: "Sample",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "WalkingSeconds",
                table: "DayTotal",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            // Walks recorded before walking time existed: the belt time of a walk (or minute) with steps was walked,
            // that of one without was not. The day cache is worked out again at start (TreadData).
            migrationBuilder.Sql("UPDATE Session SET WalkingSeconds = CASE WHEN Steps > 0 THEN ActiveSeconds ELSE 0 END;");
            migrationBuilder.Sql("UPDATE Sample SET WalkingSeconds = CASE WHEN Value > 0 THEN ActiveSeconds ELSE 0 END WHERE ActiveSeconds IS NOT NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_Session_BatchId",
                table: "Session",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Session_ExternalId",
                table: "Session",
                column: "ExternalId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Session_ImportBatch_BatchId",
                table: "Session",
                column: "BatchId",
                principalTable: "ImportBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Session_ImportBatch_BatchId",
                table: "Session");

            migrationBuilder.DropIndex(
                name: "IX_Session_BatchId",
                table: "Session");

            migrationBuilder.DropIndex(
                name: "IX_Session_ExternalId",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "BatchId",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "Interruptions",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "PendingAt",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "PendingDistanceKm",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "PendingElapsedSeconds",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "PendingEnergyKcal",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "PendingSteps",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "WalkingSeconds",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "WalkingSeconds",
                table: "Sample");

            migrationBuilder.DropColumn(
                name: "WalkingSeconds",
                table: "DayTotal");
        }
    }
}
