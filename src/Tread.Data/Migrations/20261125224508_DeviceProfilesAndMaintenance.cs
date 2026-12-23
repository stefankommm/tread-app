using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tread.Data.Migrations
{
    /// <summary>
    /// Each device's profile (what the user saved of it, and what it reported), whether its manual incline is raised,
    /// its use before the app, and a maintenance log. A walk's energy is now the app's figure (the device's with the
    /// incline added), and the device's own is kept beside it: for everything recorded before, the two are the same,
    /// so the device's figure is copied from the energy already stored. Nothing else changes.
    /// </summary>
    public partial class DeviceProfilesAndMaintenance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "DeviceEnergyKcal",
                table: "Session",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "InclineMaxPercent",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "InclineMinPercent",
                table: "Session",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "InclinePercentSeconds",
                table: "Session",
                type: "REAL",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "DeviceValue",
                table: "Sample",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "InclinePercentSeconds",
                table: "Sample",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "BaselineBeltHours",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "BaselineKm",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ImportsAdopted",
                table: "Device",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "InclineAdjustment",
                table: "Device",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InclineOn",
                table: "Device",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<double>(
                name: "LubricationIntervalKm",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MaxInclinePercent",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductName",
                table: "Device",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductUrl",
                table: "Device",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PurchaseDate",
                table: "Device",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "ReportedMaxSpeedKmh",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "ReportedMinSpeedKmh",
                table: "Device",
                type: "REAL",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SpecsJson",
                table: "Device",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WarrantyMonths",
                table: "Device",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MaintenanceEntry",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    DeviceId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    AtKm = table.Column<double>(type: "REAL", nullable: false),
                    AtBeltHours = table.Column<double>(type: "REAL", nullable: false),
                    AmountMl = table.Column<double>(type: "REAL", nullable: true),
                    Note = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaintenanceEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaintenanceEntry_Device_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Device",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            // Recorded before inclines were known: the device's energy is the energy stored.
            migrationBuilder.Sql("UPDATE Session SET DeviceEnergyKcal = EnergyKcal;");
            migrationBuilder.Sql("UPDATE Sample SET DeviceValue = Value WHERE Source = 'treadmill' AND Metric = 'energy-kcal';");

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceEntry_DeviceId_Date",
                table: "MaintenanceEntry",
                columns: new[] { "DeviceId", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaintenanceEntry");

            migrationBuilder.DropColumn(
                name: "DeviceEnergyKcal",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "InclineMaxPercent",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "InclineMinPercent",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "InclinePercentSeconds",
                table: "Session");

            migrationBuilder.DropColumn(
                name: "DeviceValue",
                table: "Sample");

            migrationBuilder.DropColumn(
                name: "InclinePercentSeconds",
                table: "Sample");

            migrationBuilder.DropColumn(
                name: "BaselineBeltHours",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "BaselineKm",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "ImportsAdopted",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "InclineAdjustment",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "InclineOn",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "LubricationIntervalKm",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "MaxInclinePercent",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "ProductName",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "ProductUrl",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "PurchaseDate",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "ReportedMaxSpeedKmh",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "ReportedMinSpeedKmh",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "SpecsJson",
                table: "Device");

            migrationBuilder.DropColumn(
                name: "WarrantyMonths",
                table: "Device");
        }
    }
}
