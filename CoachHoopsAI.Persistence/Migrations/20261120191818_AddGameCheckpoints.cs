using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHoopsAI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGameCheckpoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FormatLocked",
                table: "GameSessions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Existing (M4A) games get period-end capture enabled - the default for
            // new games. Edited by hand: EF generates false for a new bool column.
            migrationBuilder.AddColumn<bool>(
                name: "PeriodEndCaptureEnabled",
                table: "GameSessions",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "GameCheckpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Period = table.Column<int>(type: "int", nullable: false),
                    ClockRemainingSeconds = table.Column<int>(type: "int", nullable: false),
                    HomeScore = table.Column<int>(type: "int", nullable: false),
                    AwayScore = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrectedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AwayStats_Assists = table.Column<int>(type: "int", nullable: true),
                    AwayStats_Blocks = table.Column<int>(type: "int", nullable: true),
                    AwayStats_DefensiveRebounds = table.Column<int>(type: "int", nullable: true),
                    AwayStats_FieldGoalsAttempted = table.Column<int>(type: "int", nullable: true),
                    AwayStats_FieldGoalsMade = table.Column<int>(type: "int", nullable: true),
                    AwayStats_FreeThrowsAttempted = table.Column<int>(type: "int", nullable: true),
                    AwayStats_FreeThrowsMade = table.Column<int>(type: "int", nullable: true),
                    AwayStats_OffensiveRebounds = table.Column<int>(type: "int", nullable: true),
                    AwayStats_PersonalFouls = table.Column<int>(type: "int", nullable: true),
                    AwayStats_Points = table.Column<int>(type: "int", nullable: true),
                    AwayStats_Steals = table.Column<int>(type: "int", nullable: true),
                    AwayStats_ThreePointsAttempted = table.Column<int>(type: "int", nullable: true),
                    AwayStats_ThreePointsMade = table.Column<int>(type: "int", nullable: true),
                    AwayStats_Turnovers = table.Column<int>(type: "int", nullable: true),
                    HomeStats_Assists = table.Column<int>(type: "int", nullable: true),
                    HomeStats_Blocks = table.Column<int>(type: "int", nullable: true),
                    HomeStats_DefensiveRebounds = table.Column<int>(type: "int", nullable: true),
                    HomeStats_FieldGoalsAttempted = table.Column<int>(type: "int", nullable: true),
                    HomeStats_FieldGoalsMade = table.Column<int>(type: "int", nullable: true),
                    HomeStats_FreeThrowsAttempted = table.Column<int>(type: "int", nullable: true),
                    HomeStats_FreeThrowsMade = table.Column<int>(type: "int", nullable: true),
                    HomeStats_OffensiveRebounds = table.Column<int>(type: "int", nullable: true),
                    HomeStats_PersonalFouls = table.Column<int>(type: "int", nullable: true),
                    HomeStats_Points = table.Column<int>(type: "int", nullable: true),
                    HomeStats_Steals = table.Column<int>(type: "int", nullable: true),
                    HomeStats_ThreePointsAttempted = table.Column<int>(type: "int", nullable: true),
                    HomeStats_ThreePointsMade = table.Column<int>(type: "int", nullable: true),
                    HomeStats_Turnovers = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameCheckpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GameCheckpoints_GameSessions_GameSessionId",
                        column: x => x.GameSessionId,
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameCheckpoints_GameSessionId_Period_ClockRemainingSeconds",
                table: "GameCheckpoints",
                columns: new[] { "GameSessionId", "Period", "ClockRemainingSeconds" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameCheckpoints");

            migrationBuilder.DropColumn(
                name: "FormatLocked",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "PeriodEndCaptureEnabled",
                table: "GameSessions");
        }
    }
}
