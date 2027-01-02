using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Balance.Data.Helpers;

/// <summary>
/// Stores every <see cref="DateTime"/> as UTC and reads it back with <see cref="DateTimeKind.Utc"/>
/// instead of <see cref="DateTimeKind.Unspecified"/>. EF never passes null to a converter, so the
/// same converter covers nullable columns.
/// </summary>
internal sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(
            v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc)
        ) { }
}
