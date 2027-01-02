using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record UserOutput(
    UserId Id,
    string Email,
    string DisplayName,
    bool IsActive,
    DateTimeOffset? LockoutEnd
);

public sealed record UserProfileOutput(
    UserId Id,
    string Email,
    string DisplayName,
    string? Language,
    string? DateFormat,
    string? NumberFormat,
    string? Theme
);
