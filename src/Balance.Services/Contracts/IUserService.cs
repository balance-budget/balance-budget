using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// The users sharing the ledger (ADR-0015, ADR-0016): the first-run setup, administration, and
/// each user's own profile. Signing in stays with the host, which owns the cookie.
/// </summary>
public interface IUserService
{
    Task<IReadOnlyList<UserOutput>> ListAsync(CancellationToken cancellationToken);

    Task<Result<UserOutput>> CreateAsync(
        CreateUserInput input,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Creates the first user. Refused with <see cref="NotFoundError"/> once any user exists or
    /// when a configured setup token does not match, so probing the wizard reveals nothing.
    /// </summary>
    Task<Result<UserProfileOutput>> SetUpAsync(
        CreateUserInput input,
        string? setupToken,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Locks the user out and ends their sessions. Refused for the caller themselves and for the
    /// last active user.
    /// </summary>
    Task<Result> DisableAsync(UserId id, UserId currentUserId, CancellationToken cancellationToken);

    Task<Result> EnableAsync(UserId id, CancellationToken cancellationToken);

    Task<Result<UserProfileOutput>> GetProfileAsync(UserId id, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the display preferences; a null value resets one to the SPA default. The values
    /// are opaque to the backend (ADR-0022).
    /// </summary>
    Task<Result> UpdatePreferencesAsync(
        UserId id,
        UserPreferencesInput input,
        CancellationToken cancellationToken
    );
}

public sealed record CreateUserInput(string Email, string Password, string DisplayName);

public sealed record UserPreferencesInput(
    string? Language,
    string? DateFormat,
    string? NumberFormat,
    string? Theme
);
