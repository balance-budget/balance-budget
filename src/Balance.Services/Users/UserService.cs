using System.Security.Cryptography;
using System.Text;
using Balance.Configuration.Options;
using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Balance.Services.Users;

internal sealed class UserService : IUserService
{
    private readonly BalanceDbContext _dbContext;
    private readonly UserManager<BalanceUser> _userManager;
    private readonly AuthOptions _authOptions;
    private readonly TimeProvider _timeProvider;

    public UserService(
        BalanceDbContext dbContext,
        UserManager<BalanceUser> userManager,
        IOptions<AuthOptions> authOptions,
        TimeProvider timeProvider
    )
    {
        ArgumentNullException.ThrowIfNull(authOptions);

        _dbContext = dbContext;
        _userManager = userManager;
        _authOptions = authOptions.Value;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<UserOutput>> ListAsync(CancellationToken cancellationToken)
    {
        // SQLite cannot translate a DateTimeOffset comparison on LockoutEnd, so the rows are
        // materialized first. The user set is tiny.
        var rows = await _dbContext
            .Users.AsNoTracking()
            .OrderBy(u => u.Email)
            .Select(u => new
            {
                u.Id,
                u.Email,
                u.DisplayName,
                u.LockoutEnd,
            })
            .ToListAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow();
        return
        [
            .. rows.Select(r => new UserOutput(
                r.Id,
                r.Email ?? string.Empty,
                r.DisplayName,
                IsActive(r.LockoutEnd, now),
                r.LockoutEnd
            )),
        ];
    }

    public async Task<Result<UserOutput>> CreateAsync(
        CreateUserInput input,
        CancellationToken cancellationToken
    )
    {
        var created = await CreateUserAsync(input);
        if (created.IsFailure)
            return created.Error;

        var user = created.Value;
        return new UserOutput(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            IsActive: true,
            LockoutEnd: null
        );
    }

    public async Task<Result<UserProfileOutput>> SetUpAsync(
        CreateUserInput input,
        string? setupToken,
        CancellationToken cancellationToken
    )
    {
        // Once a user exists the wizard is gone for good, and it answers "not found" rather
        // than "conflict" so probing it does not reveal it ever existed (ADR-0016).
        if (await _dbContext.Users.AnyAsync(cancellationToken) || !SetupTokenMatches(setupToken))
            return new NotFoundError("Setup", string.Empty);

        var created = await CreateUserAsync(input);
        return created.IsFailure ? created.Error : ToProfile(created.Value);
    }

    public async Task<Result> DisableAsync(
        UserId id,
        UserId currentUserId,
        CancellationToken cancellationToken
    )
    {
        if (id == currentUserId)
        {
            return new InvariantError(
                ErrorCodes.UserCannotDisableSelf,
                "You cannot disable the account you are currently signed in as."
            );
        }

        var now = _timeProvider.GetUtcNow();
        var lockoutEnds = await _dbContext
            .Users.Select(u => u.LockoutEnd)
            .ToListAsync(cancellationToken);
        if (lockoutEnds.Count(end => IsActive(end, now)) <= 1)
        {
            return new InvariantError(
                ErrorCodes.UserLastActive,
                "At least one user must remain active."
            );
        }

        var user = await FindAsync(id, cancellationToken);
        if (user is null)
            return new NotFoundError("User", id.Value.ToString());

        await _userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);
        // A new security stamp rejects the user's existing cookie sessions on next validation.
        await _userManager.UpdateSecurityStampAsync(user);
        return Result.Success;
    }

    public async Task<Result> EnableAsync(UserId id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id, cancellationToken);
        if (user is null)
            return new NotFoundError("User", id.Value.ToString());

        await _userManager.SetLockoutEndDateAsync(user, null);
        await _userManager.ResetAccessFailedCountAsync(user);
        return Result.Success;
    }

    public async Task<Result<UserProfileOutput>> GetProfileAsync(
        UserId id,
        CancellationToken cancellationToken
    )
    {
        var user = await FindAsync(id, cancellationToken);
        return user is null ? new NotFoundError("User", id.Value.ToString()) : ToProfile(user);
    }

    public async Task<Result> UpdatePreferencesAsync(
        UserId id,
        UserPreferencesInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        var user = await FindAsync(id, cancellationToken);
        if (user is null)
            return new NotFoundError("User", id.Value.ToString());

        user.Language = input.Language;
        user.DateFormat = input.DateFormat;
        user.NumberFormat = input.NumberFormat;
        user.Theme = input.Theme;
        var result = await _userManager.UpdateAsync(user);
        return result.Succeeded ? Result.Success : Invalid(result);
    }

    private async Task<Result<BalanceUser>> CreateUserAsync(CreateUserInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var user = new BalanceUser
        {
            Id = new UserId(Guid.CreateVersion7()),
            Email = input.Email,
            UserName = input.Email,
            DisplayName = input.DisplayName,
        };
        var result = await _userManager.CreateAsync(user, input.Password);
        return result.Succeeded ? user : Invalid(result);
    }

    // A configured setup token must match exactly, compared in constant time. Without one any
    // value is accepted; the empty-table guard still applies.
    private bool SetupTokenMatches(string? setupToken)
    {
        if (string.IsNullOrEmpty(_authOptions.SetupToken))
            return true;
        if (string.IsNullOrEmpty(setupToken))
            return false;

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(_authOptions.SetupToken),
            Encoding.UTF8.GetBytes(setupToken)
        );
    }

    private Task<BalanceUser?> FindAsync(UserId id, CancellationToken cancellationToken) =>
        _userManager.Users.FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    private static bool IsActive(DateTimeOffset? lockoutEnd, DateTimeOffset now) =>
        lockoutEnd is null || lockoutEnd <= now;

    private static UserProfileOutput ToProfile(BalanceUser user) =>
        new(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            user.Language,
            user.DateFormat,
            user.NumberFormat,
            user.Theme
        );

    private static InvariantError Invalid(IdentityResult result) =>
        new(
            ErrorCodes.UserInvalid,
            string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"))
        );
}
