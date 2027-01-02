using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

/// <summary>
/// Personal access tokens (ADR-0016): <c>bal_pat_</c> followed by 256 random bits, stored only as
/// a SHA-256 hash.
/// </summary>
public interface IApiTokenService
{
    Task<IReadOnlyList<ApiTokenOutput>> ListAsync(CancellationToken cancellationToken);

    Task<Result<CreatedApiTokenOutput>> CreateAsync(
        UserId userId,
        CreateApiTokenInput input,
        CancellationToken cancellationToken
    );

    Task<Result> RevokeAsync(ApiTokenId id, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a presented token to its owner and records its use. Fails with an
    /// <see cref="InvariantError"/> describing why an unknown, revoked, or expired token, or
    /// one whose owner is missing or locked out, is refused.
    /// </summary>
    Task<Result<ApiTokenOwnerOutput>> AuthenticateAsync(
        string token,
        CancellationToken cancellationToken
    );
}

public static class ApiTokenFormat
{
    /// <summary>Identifies a personal access token on the wire.</summary>
    public const string Prefix = "bal_pat_";
}

public sealed record CreateApiTokenInput(string Name, DateTime? ExpiresAt);
