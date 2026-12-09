using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Migrations
{
    /// <inheritdoc />
    public partial class AddMixedSubscriptionPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SecondarySessionsUsed",
                table: "Subscriptions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SecondaryActivityType",
                table: "SubscriptionPlans",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SecondarySessionCount",
                table: "SubscriptionPlans",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Subscription_SecondarySessionsUsed",
                table: "Subscriptions",
                sql: "\"SecondarySessionsUsed\" >= 0 AND \"SecondarySessionsUsed\" <= \"SessionsUsed\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SubscriptionPlan_ActivityCredits",
                table: "SubscriptionPlans",
                sql: "(\"SecondaryActivityType\" IS NULL AND \"SecondarySessionCount\" = 0) OR (\"SecondaryActivityType\" IS NOT NULL AND \"SecondarySessionCount\" > 0 AND \"SecondarySessionCount\" < \"SessionCount\" AND \"SecondaryActivityType\" <> \"ActivityType\")");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Subscription_SecondarySessionsUsed",
                table: "Subscriptions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SubscriptionPlan_ActivityCredits",
                table: "SubscriptionPlans");

            migrationBuilder.DropColumn(
                name: "SecondarySessionsUsed",
                table: "Subscriptions");

            migrationBuilder.DropColumn(
                name: "SecondaryActivityType",
                table: "SubscriptionPlans");

            migrationBuilder.DropColumn(
                name: "SecondarySessionCount",
                table: "SubscriptionPlans");
        }
    }
}
