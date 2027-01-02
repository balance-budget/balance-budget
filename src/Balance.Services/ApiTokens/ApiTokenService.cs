using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Balance.Services.ApiTokens;

internal sealed class ApiTokenService : IApiTokenService
{
    private readonly BalanceDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public ApiTokenService(BalanceDbContext dbContext, TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<ApiTokenOutput>> ListAsync(
        CancellationToken cancellationToken
    ) =>
        await _dbContext
            .ApiTokens.AsNoTracking()
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new ApiTokenOutput(
                t.Id,
                t.UserId,
                t.Name,
                t.Prefix,
                t.Last4,
                t.CreatedAt,
                t.LastUsedAt,
                t.ExpiresAt,
                t.RevokedAt
            ))
            .ToListAsync(cancellationToken);

    public async Task<Result<CreatedApiTokenOutput>> CreateAsync(
        UserId userId,
        CreateApiTokenInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        // 32 bytes = 256 bits of entropy, base64url so the value is URL and header safe.
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var plaintext = $"{ApiTokenFormat.Prefix}{secret}";

        var token = new ApiToken
        {
            Id = new ApiTokenId(Guid.CreateVersion7()),
            UserId = userId,
            Name = input.Name,
            TokenHash = Hash(plaintext),
            Prefix = ApiTokenFormat.Prefix,
            Last4 = secret[^4..],
            ExpiresAt = input.ExpiresAt,
        };
        _dbContext.ApiTokens.Add(token);
        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        if (saveResult.IsFailure)
            return saveResult.Error;

        return new CreatedApiTokenOutput(
            new ApiTokenOutput(
                token.Id,
                token.UserId,
                token.Name,
                token.Prefix,
                token.Last4,
                token.CreatedAt,
                token.LastUsedAt,
                token.ExpiresAt,
                token.RevokedAt
            ),
            plaintext
        );
    }

    public async Task<Result> RevokeAsync(ApiTokenId id, CancellationToken cancellationToken)
    {
        var token = await _dbContext.ApiTokens.FirstOrDefaultAsync(
            t => t.Id == id,
            cancellationToken
        );
        if (token is null)
            return new NotFoundError("ApiToken", id.Value.ToString());

        if (token.RevokedAt is not null)
            return Result.Success;

        token.RevokedAt = _timeProvider.GetUtcNow().UtcDateTime;
        var saveResult = await _dbContext.SaveChangesAndCatchAsync(cancellationToken);
        return saveResult.IsFailure ? saveResult.Error : Result.Success;
    }

    public async Task<Result<ApiTokenOwnerOutput>> AuthenticateAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(token);

        var hash = Hash(token);
        var row = await _dbContext.ApiTokens.FirstOrDefaultAsync(
            t => t.TokenHash == hash,
            cancellationToken
        );
        if (row is null)
            return Rejected("Unknown token.");

        var now = _timeProvider.GetUtcNow();
        if (row.RevokedAt is not null)
            return Rejected("Token has been revoked.");

        if (row.ExpiresAt is { } expiresAt && expiresAt <= now.UtcDateTime)
            return Rejected("Token has expired.");

        var user = await _dbContext
            .Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == row.UserId, cancellationToken);
        if (user is null)
            return Rejected("Token owner is missing.");

        if (user.LockoutEnd is { } lockoutEnd && lockoutEnd > now)
            return Rejected("Token owner is locked out.");

        // Best effort: a failed LastUsedAt update never blocks an otherwise valid token.
        row.LastUsedAt = now.UtcDateTime;
        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) { }

        return new ApiTokenOwnerOutput(
            row.Id,
            user.Id,
            user.UserName ?? user.Email ?? string.Empty,
            user.Email ?? string.Empty
        );
    }

    // The token carries 256 random bits, so a fast hash is enough; there is no low-entropy
    // input to brute force (ADR-0016).
    private static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static InvariantError Rejected(string message) =>
        new(ErrorCodes.ApiTokenRejected, message);
}
