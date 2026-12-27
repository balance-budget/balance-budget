using Balance.Data.Entities;
using Balance.Data.Entities.Enums;
using Balance.Data.Entities.Ids;
using Balance.Data.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Balance.Data.Configurations;

internal sealed class BankAccountConfiguration : IEntityTypeConfiguration<BankAccount>
{
    public void Configure(EntityTypeBuilder<BankAccount> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankAccounts", t =>
        {
            t.HasCheckConstraint(
                "CK_BankAccounts_OwnershipXor",
                "(\"AccountId\" IS NULL) <> (\"CounterpartyId\" IS NULL)"
            );
            t.HasCheckConstraint(
                "CK_BankAccounts_IdentifierByType",
                "(\"Type\" = 'Current' AND \"Iban\" IS NOT NULL)"
                    + " OR (\"Type\" = 'Savings' AND (\"Iban\" IS NOT NULL OR \"AccountNumber\" IS NOT NULL))"
                    + " OR (\"Type\" = 'Card' AND \"CardIdentifier\" IS NOT NULL)"
            );
            t.HasCheckConstraint(
                "CK_BankAccounts_CardOwnedOnly",
                "\"Type\" <> 'Card' OR \"AccountId\" IS NOT NULL"
            );
            t.HasCheckConstraint(
                "CK_BankAccounts_CurrencyRequiredWhenOwned",
                "\"AccountId\" IS NULL OR \"CurrencyCode\" IS NOT NULL"
            );
            // A Funding account is only meaningful for a Card, and nothing settles against
            // itself (ADR 0038). The referenced row being a Current account you own is
            // enforced in the service layer, which can report it as a validation error.
            t.HasCheckConstraint(
                "CK_BankAccounts_FundingCardOnly",
                "\"FundingBankAccountId\" IS NULL"
                    + " OR (\"Type\" = 'Card' AND \"FundingBankAccountId\" <> \"Id\")"
            );
        });

        builder.HasKey(b => b.Id);

        builder.Property(b => b.Id).HasConversion<BankAccountId.EfCoreValueConverter>();

        builder
            .Property(b => b.Type)
            .HasConversion<string>()
            .HasMaxLength(16)
            .HasDefaultValue(BankAccountType.Current)
            .IsRequired();

        builder.Property(b => b.Iban).HasMaxLength(34);
        builder.Property(b => b.AccountNumber).HasMaxLength(64);
        builder.Property(b => b.CardIdentifier).HasMaxLength(64);
        builder.Property(b => b.Bic).HasMaxLength(11);
        builder.Property(b => b.BankName).HasMaxLength(128);
        builder.Property(b => b.AccountHolderName).HasMaxLength(128);
        builder.Property(b => b.ImporterKey).HasMaxLength(64);

        builder
            .Property(b => b.CurrencyCode)
            .HasConversion<CurrencyCode.EfCoreValueConverter>()
            .HasMaxLength(8);

        builder
            .Property(b => b.FundingBankAccountId)
            .HasConversion<BankAccountId.EfCoreValueConverter>();

        builder.Property(b => b.AccountId).HasConversion<AccountId.EfCoreValueConverter>();
        builder
            .Property(b => b.CounterpartyId)
            .HasConversion<CounterpartyId.EfCoreValueConverter>();

        builder.Property(b => b.CreatedAt).HasConversion(DateConverters.UtcConverter);
        builder.Property(b => b.UpdatedAt).HasConversion(DateConverters.UtcConverter);

        builder
            .HasOne<Currency>()
            .WithMany()
            .HasForeignKey(b => b.CurrencyCode)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne<Account>()
            .WithMany()
            .HasForeignKey(b => b.AccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne<Counterparty>()
            .WithMany()
            .HasForeignKey(b => b.CounterpartyId)
            .OnDelete(DeleteBehavior.Restrict);

        // Restrict, not SetNull: silently unlinking a card when its funding account is deleted
        // would turn a loud ImportIbanMismatch (ADR 0038) into a silently null counterparty on
        // every future pay-down row.
        builder
            .HasOne(b => b.FundingBankAccount)
            .WithMany()
            .HasForeignKey(b => b.FundingBankAccountId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasIndex(b => b.Iban)
            .IsUnique()
            .HasFilter("\"Iban\" IS NOT NULL")
            .HasDatabaseName("IX_BankAccounts_Iban");

        // Identifiers are stored in canonical form (ADR 0042), so each column's unique index also
        // catches the same identifier written two ways. They cover every owner: a value two
        // BankAccounts share could never resolve as a Counter-side BankAccount. A value repeated
        // across columns is refused by the service layer.
        builder
            .HasIndex(b => b.AccountNumber)
            .IsUnique()
            .HasFilter("\"AccountNumber\" IS NOT NULL")
            .HasDatabaseName("IX_BankAccounts_AccountNumber");

        builder
            .HasIndex(b => b.CardIdentifier)
            .IsUnique()
            .HasFilter("\"CardIdentifier\" IS NOT NULL")
            .HasDatabaseName("IX_BankAccounts_CardIdentifier");

        builder
            .HasIndex(b => b.AccountId)
            .IsUnique()
            .HasFilter("\"AccountId\" IS NOT NULL")
            .HasDatabaseName("IX_BankAccounts_AccountId");

        builder.HasIndex(b => b.CounterpartyId).HasDatabaseName("IX_BankAccounts_CounterpartyId");

        builder
            .HasIndex(b => b.FundingBankAccountId)
            .HasDatabaseName("IX_BankAccounts_FundingBankAccountId");
    }
}
