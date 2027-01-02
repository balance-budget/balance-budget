using Balance.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Balance.Data.Configurations;

internal sealed class BankTransactionMetadataKeyConfiguration
    : IEntityTypeConfiguration<BankTransactionMetadataKey>
{
    public void Configure(EntityTypeBuilder<BankTransactionMetadataKey> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("BankTransactionMetadataKeys");

        builder.HasKey(k => k.Id);

        builder.Property(k => k.Name).IsRequired().HasMaxLength(128);

        builder
            .HasIndex(k => k.Name)
            .IsUnique()
            .HasDatabaseName("UX_BankTransactionMetadataKeys_Name");
    }
}
