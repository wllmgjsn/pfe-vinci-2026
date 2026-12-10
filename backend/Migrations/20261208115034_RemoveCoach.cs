using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCoach : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The Coach role no longer exists: any leftover account becomes a disabled client,
            // so that it can still be read and grants no staff access.
            migrationBuilder.Sql(
                """UPDATE "Users" SET "Role" = 'Client', "IsActive" = FALSE WHERE "Role" = 'Coach';""");

            migrationBuilder.DropForeignKey(
                name: "FK_Sessions_Users_CoachId",
                table: "Sessions");

            migrationBuilder.DropForeignKey(
                name: "FK_TimeSlots_Users_DefaultCoachId",
                table: "TimeSlots");

            migrationBuilder.DropIndex(
                name: "IX_TimeSlots_DefaultCoachId",
                table: "TimeSlots");

            migrationBuilder.DropIndex(
                name: "IX_Sessions_CoachId",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "DefaultCoachId",
                table: "TimeSlots");

            migrationBuilder.DropColumn(
                name: "CoachId",
                table: "Sessions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DefaultCoachId",
                table: "TimeSlots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoachId",
                table: "Sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TimeSlots_DefaultCoachId",
                table: "TimeSlots",
                column: "DefaultCoachId");

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_CoachId",
                table: "Sessions",
                column: "CoachId");

            migrationBuilder.AddForeignKey(
                name: "FK_Sessions_Users_CoachId",
                table: "Sessions",
                column: "CoachId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_TimeSlots_Users_DefaultCoachId",
                table: "TimeSlots",
                column: "DefaultCoachId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
