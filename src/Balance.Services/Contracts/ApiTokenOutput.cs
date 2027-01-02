using Balance.Data.Entities.Ids;

namespace Balance.Services.Contracts;

public sealed record ApiTokenOutput(
    ApiTokenId Id,
    UserId UserId,
    string Name,
    string Prefix,
    string Last4,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    DateTime? ExpiresAt,
    DateTime? RevokedAt
);

/// <summary>
/// Returned exactly once when minting a token. <see cref="Token"/> is the plaintext value; it
/// cannot be recovered afterwards.
/// </summary>
public sealed record CreatedApiTokenOutput(ApiTokenOutput Metadata, string Token);

public sealed record ApiTokenOwnerOutput(
    ApiTokenId TokenId,
    UserId UserId,
    string UserName,
    string Email
);
