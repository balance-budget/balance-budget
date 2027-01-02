using Balance.Data;
using Balance.Data.Entities;
using Balance.Data.Entities.Ids;
using Balance.Tests.Api.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Balance.Tests.Data;

internal sealed class TimestampTests : EndpointsTestsBase
{
    [Test]
    public async Task Insert_stamps_CreatedAt_and_UpdatedAt(CancellationToken cancellationToken)
    {
        var id = await InsertCounterpartyAsync(cancellationToken);

        var counterparty = await FindAsync(id, cancellationToken);

        await Assert.That(counterparty.CreatedAt).IsNotEqualTo(default(DateTime));
        await Assert.That(counterparty.UpdatedAt).IsEqualTo(counterparty.CreatedAt);
    }

    [Test]
    public async Task Update_stamps_UpdatedAt_only(CancellationToken cancellationToken)
    {
        var id = await InsertCounterpartyAsync(cancellationToken);
        var inserted = await FindAsync(id, cancellationToken);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
            var counterparty = await dbContext.Counterparties.SingleAsync(
                c => c.Id == id,
                cancellationToken
            );
            counterparty.Name = $"Renamed {Guid.NewGuid():N}";
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var updated = await FindAsync(id, cancellationToken);
        await Assert.That(updated.CreatedAt).IsEqualTo(inserted.CreatedAt);
        await Assert.That(updated.UpdatedAt).IsGreaterThan(inserted.UpdatedAt);
    }

    [Test]
    public async Task Touch_stamps_UpdatedAt_without_other_changes(
        CancellationToken cancellationToken
    )
    {
        var id = await InsertCounterpartyAsync(cancellationToken);
        var inserted = await FindAsync(id, cancellationToken);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
            var counterparty = await dbContext.Counterparties.SingleAsync(
                c => c.Id == id,
                cancellationToken
            );
            dbContext.Touch(counterparty);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var touched = await FindAsync(id, cancellationToken);
        await Assert.That(touched.UpdatedAt).IsGreaterThan(inserted.UpdatedAt);
    }

    private async Task<CounterpartyId> InsertCounterpartyAsync(CancellationToken cancellationToken)
    {
        var id = new CounterpartyId(Guid.CreateVersion7());
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
        dbContext.Counterparties.Add(new Counterparty { Id = id, Name = $"Stamped {id.Value}" });
        await dbContext.SaveChangesAsync(cancellationToken);
        return id;
    }

    private async Task<Counterparty> FindAsync(
        CounterpartyId id,
        CancellationToken cancellationToken
    )
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BalanceDbContext>();
        return await dbContext
            .Counterparties.AsNoTracking()
            .SingleAsync(c => c.Id == id, cancellationToken);
    }
}
