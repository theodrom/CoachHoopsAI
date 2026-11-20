using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHoopsAI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    HomeTeamName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    AwayTeamName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    MyTeamSide = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    GameDate = table.Column<DateOnly>(type: "date", nullable: false),
                    RegulationPeriods = table.Column<int>(type: "int", nullable: false),
                    RegulationPeriodMinutes = table.Column<int>(type: "int", nullable: false),
                    OvertimePeriodMinutes = table.Column<int>(type: "int", nullable: false),
                    GameFormatName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Competition = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Season = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    VenueName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    City = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    NeutralSite = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Officials = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_CreatedUtc",
                table: "GameSessions",
                column: "CreatedUtc");

            migrationBuilder.CreateIndex(
                name: "IX_GameSessions_GameDate",
                table: "GameSessions",
                column: "GameDate");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameSessions");
        }
    }
}
