using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentHub.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutboxBatchId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Add the column as nullable, because existing rows have no value yet.
            migrationBuilder.AddColumn<string>(
                name: "batch_id",
                schema: "payment_hub",
                table: "outbox_message",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            // 2. Fill it from the payment each outbox row belongs to. An empty default would be wrong.
            migrationBuilder.Sql(@"
                UPDATE payment_hub.outbox_message o
                SET batch_id = p.batch_id
                FROM payment_hub.payment p
                WHERE p.id = o.payment_id;");

            // 3. Only now make it required.
            migrationBuilder.AlterColumn<string>(
                name: "batch_id",
                schema: "payment_hub",
                table: "outbox_message",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "batch_id",
                schema: "payment_hub",
                table: "outbox_message");
        }
    }
}
