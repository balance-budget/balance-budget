using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Balance.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class NormalizeBankAccountIdentifiers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_BankAccounts_AccountNumber_Owned",
            table: "BankAccounts"
        );

        migrationBuilder.DropIndex(
            name: "IX_BankAccounts_CardIdentifier_Owned",
            table: "BankAccounts"
        );

        // Two BankAccounts whose identifiers become equal once normalized fail this migration on
        // purpose, on IX_BankAccounts_Iban here or on the indexes created below: which one is right
        // is the user's call, not the migration's.
        migrationBuilder.Sql(
            $"""
            UPDATE "BankAccounts" SET
                "Iban" = {Normalize("Iban")},
                "AccountNumber" = {Normalize("AccountNumber")},
                "CardIdentifier" = {Normalize("CardIdentifier")};
            """
        );
        migrationBuilder.Sql(
            $"""
            UPDATE "BankTransactions"
            SET "CounterpartyAccountNumber" = {Normalize("CounterpartyAccountNumber")}
            WHERE "CounterpartyAccountNumber" IS NOT NULL;
            """
        );

        migrationBuilder.CreateIndex(
            name: "IX_BankAccounts_AccountNumber",
            table: "BankAccounts",
            column: "AccountNumber",
            unique: true,
            filter: "\"AccountNumber\" IS NOT NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_BankAccounts_CardIdentifier",
            table: "BankAccounts",
            column: "CardIdentifier",
            unique: true,
            filter: "\"CardIdentifier\" IS NOT NULL"
        );
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_BankAccounts_AccountNumber", table: "BankAccounts");

        migrationBuilder.DropIndex(name: "IX_BankAccounts_CardIdentifier", table: "BankAccounts");

        migrationBuilder.CreateIndex(
            name: "IX_BankAccounts_AccountNumber_Owned",
            table: "BankAccounts",
            column: "AccountNumber",
            unique: true,
            filter: "\"AccountNumber\" IS NOT NULL AND \"AccountId\" IS NOT NULL"
        );

        migrationBuilder.CreateIndex(
            name: "IX_BankAccounts_CardIdentifier_Owned",
            table: "BankAccounts",
            column: "CardIdentifier",
            unique: true,
            filter: "\"CardIdentifier\" IS NOT NULL AND \"AccountId\" IS NOT NULL"
        );
    }

    // Same character set as BankAccountIdentifiers.Normalize: spaces, tab, CR, LF, NBSP, '-', '.'.
    private static string Normalize(string column)
    {
        var stripped = $"\"{column}\"";
        foreach (
            var separator in new[]
            {
                "' '",
                "char(9)",
                "char(13)",
                "char(10)",
                "char(160)",
                "'-'",
                "'.'",
            }
        )
            stripped = $"REPLACE({stripped}, {separator}, '')";
        return $"NULLIF(UPPER({stripped}), '')";
    }
}
