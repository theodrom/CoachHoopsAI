using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoachHoopsAI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hand-edited from the generated defaultValue: 0. Every existing checkpoint
            // is at its first tracked revision (GameCheckpoint.FirstRevision); with no
            // verification recorded, it reads as "not verified" and stays reviewable.
            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "GameCheckpoints",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "VerifiedRevision",
                table: "GameCheckpoints",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedUtc",
                table: "GameCheckpoints",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GameObservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GameSessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameObservations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GameObservations_GameSessions_GameSessionId",
                        column: x => x.GameSessionId,
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameObservations_GameSessionId_CreatedUtc",
                table: "GameObservations",
                columns: new[] { "GameSessionId", "CreatedUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_GameObservations_GameSessionId_OperationId",
                table: "GameObservations",
                columns: new[] { "GameSessionId", "OperationId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameObservations");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "GameCheckpoints");

            migrationBuilder.DropColumn(
                name: "VerifiedRevision",
                table: "GameCheckpoints");

            migrationBuilder.DropColumn(
                name: "VerifiedUtc",
                table: "GameCheckpoints");
        }
    }
}
