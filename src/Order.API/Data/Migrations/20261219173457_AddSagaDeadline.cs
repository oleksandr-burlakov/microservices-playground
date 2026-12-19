using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Order.API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSagaDeadline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Not a rename: the old column held Quartz schedule tokens, which mean nothing to the new deadline.
            migrationBuilder.DropColumn(
                name: "ReleaseRetryTokenId",
                table: "OrderSagas");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DeadlineAt",
                table: "OrderSagas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeadlineToken",
                table: "OrderSagas",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagas_DeadlineAt",
                table: "OrderSagas",
                column: "DeadlineAt",
                filter: "\"DeadlineAt\" IS NOT NULL");

            // Sagas already in flight get a deadline, so none of them waits forever. A release that was waiting
            // for a Quartz retry is sent again right away (its scheduled message is gone with Quartz).
            migrationBuilder.Sql("""
                UPDATE "OrderSagas" SET "DeadlineToken" = gen_random_uuid(), "DeadlineAt" = CASE "CurrentState"
                    WHEN 'AwaitingInventoryRelease' THEN now()
                    WHEN 'AwaitingReservation' THEN now() + interval '15 minutes'
                    WHEN 'AwaitingCharge' THEN now() + interval '15 minutes'
                    ELSE now() + interval '7 days'
                END
                WHERE "CurrentState" IN ('AwaitingInventoryRelease', 'AwaitingReservation', 'AwaitingCharge', 'Confirmed', 'Failed');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OrderSagas_DeadlineAt",
                table: "OrderSagas");

            migrationBuilder.DropColumn(
                name: "DeadlineAt",
                table: "OrderSagas");

            migrationBuilder.DropColumn(
                name: "DeadlineToken",
                table: "OrderSagas");

            migrationBuilder.AddColumn<Guid>(
                name: "ReleaseRetryTokenId",
                table: "OrderSagas",
                type: "uuid",
                nullable: true);
        }
    }
}
