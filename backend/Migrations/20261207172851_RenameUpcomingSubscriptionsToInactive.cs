using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class RenameUpcomingSubscriptionsToInactive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The status is stored as text; a waiting pack is now an inactive one.
            migrationBuilder.Sql(
                """UPDATE "Subscriptions" SET "Status" = 'Inactive' WHERE "Status" = 'Upcoming';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """UPDATE "Subscriptions" SET "Status" = 'Upcoming' WHERE "Status" = 'Inactive';""");
        }
    }
}
