using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Balance.Data.Configurations;

internal sealed class LoanPartRatePeriodConfiguration : IEntityTypeConfiguration<LoanPartRatePeriod>
{
    public void Configure(EntityTypeBuilder<LoanPartRatePeriod> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("LoanPartRatePeriods");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.LoanPartId).IsRequired();

        builder.Property(r => r.EffectiveDate).IsRequired();

        builder.Property(r => r.AnnualRatePercent).HasPrecision(8, 4).IsRequired();

        // One rate per (part, effective date): "the rate in force" must be unambiguous.
        builder
            .HasIndex(r => new { r.LoanPartId, r.EffectiveDate })
            .IsUnique()
            .HasDatabaseName("IX_LoanPartRatePeriods_LoanPartId_EffectiveDate");
    }
}
