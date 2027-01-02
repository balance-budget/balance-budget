using Balance.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Balance.Data.Configurations;

internal sealed class CounterpartyConfiguration : IEntityTypeConfiguration<Counterparty>
{
    public void Configure(EntityTypeBuilder<Counterparty> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Counterparties");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name).IsRequired().HasMaxLength(128);

        builder.HasIndex(c => c.Name).IsUnique().HasDatabaseName("IX_Counterparties_Name");
    }
}
