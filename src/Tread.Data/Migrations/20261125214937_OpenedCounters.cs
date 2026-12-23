using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tread.Data.Migrations
{
    /// <inheritdoc />
    public partial class OpenedCounters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "OpenedAt",
                table: "Session",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "OpenedDistanceKm",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "OpenedElapsedSeconds",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "OpenedEnergyKcal",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OpenedSteps",
                table: "Session",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OpenedAt",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "OpenedDistanceKm",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "OpenedElapsedSeconds",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "OpenedEnergyKcal",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "OpenedSteps",
                table: "Session");
        }
    }
}
