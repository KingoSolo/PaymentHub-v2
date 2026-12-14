using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaymentHub.MockBank.Migrations
{
    /// <inheritdoc />
    public partial class SnakeCaseColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Status",
                schema: "mock_bank",
                table: "transfers",
                newName: "status");

            migrationBuilder.RenameColumn(
                name: "Currency",
                schema: "mock_bank",
                table: "transfers",
                newName: "currency");

            migrationBuilder.RenameColumn(
                name: "Amount",
                schema: "mock_bank",
                table: "transfers",
                newName: "amount");

            migrationBuilder.RenameColumn(
                name: "Id",
                schema: "mock_bank",
                table: "transfers",
                newName: "id");

            migrationBuilder.RenameColumn(
                name: "IdempotencyKey",
                schema: "mock_bank",
                table: "transfers",
                newName: "idempotency_key");

            migrationBuilder.RenameColumn(
                name: "CreatedAt",
                schema: "mock_bank",
                table: "transfers",
                newName: "created_at");

            migrationBuilder.RenameColumn(
                name: "BeneficiaryAccount",
                schema: "mock_bank",
                table: "transfers",
                newName: "beneficiary_account");

            migrationBuilder.RenameColumn(
                name: "BankReference",
                schema: "mock_bank",
                table: "transfers",
                newName: "bank_reference");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "status",
                schema: "mock_bank",
                table: "transfers",
                newName: "Status");

            migrationBuilder.RenameColumn(
                name: "currency",
                schema: "mock_bank",
                table: "transfers",
                newName: "Currency");

            migrationBuilder.RenameColumn(
                name: "amount",
                schema: "mock_bank",
                table: "transfers",
                newName: "Amount");

            migrationBuilder.RenameColumn(
                name: "id",
                schema: "mock_bank",
                table: "transfers",
                newName: "Id");

            migrationBuilder.RenameColumn(
                name: "idempotency_key",
                schema: "mock_bank",
                table: "transfers",
                newName: "IdempotencyKey");

            migrationBuilder.RenameColumn(
                name: "created_at",
                schema: "mock_bank",
                table: "transfers",
                newName: "CreatedAt");

            migrationBuilder.RenameColumn(
                name: "beneficiary_account",
                schema: "mock_bank",
                table: "transfers",
                newName: "BeneficiaryAccount");

            migrationBuilder.RenameColumn(
                name: "bank_reference",
                schema: "mock_bank",
                table: "transfers",
                newName: "BankReference");
        }
    }
}
