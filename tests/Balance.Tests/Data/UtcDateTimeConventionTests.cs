using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Tests.Api.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Balance.Tests.Data;

internal sealed class UtcDateTimeConventionTests : EndpointsTestsBase
{
    [Test]
    public async Task DateTime_columns_round_trip_as_utc(CancellationToken cancellationToken)
    {
        var userId = new UserId(Guid.CreateVersion7());
        var tokenId = new ApiTokenId(Guid.CreateVersion7());
        var expiresAt = new DateTime(2026, 5, 20, 12, 0, 0, DateTimeKind.Local);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
            dbContext.Users.Add(
                new BalanceUser
                {
                    Id = userId,
                    UserName = "utc@example.com",
                    DisplayName = "Utc",
                }
            );
            dbContext.ApiTokens.Add(
                new ApiToken
                {
                    Id = tokenId,
                    UserId = userId,
                    Name = "utc",
                    TokenHash = new string('a', 64),
                    Prefix = "bal_pat_",
                    Last4 = "abcd",
                    ExpiresAt = expiresAt,
                }
            );
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
            var token = await dbContext
                .ApiTokens.AsNoTracking()
                .SingleAsync(t => t.Id == tokenId, cancellationToken);

            await Assert.That(token.CreatedAt.Kind).IsEqualTo(DateTimeKind.Utc);
            await Assert.That(token.ExpiresAt!.Value.Kind).IsEqualTo(DateTimeKind.Utc);
            await Assert.That(token.ExpiresAt.Value).IsEqualTo(expiresAt.ToUniversalTime());
        }
    }
}
