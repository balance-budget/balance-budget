using Balance.Data.Entities.Ids;
using Balance.Services.Contracts;
using Balance.Tests.Api.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace Balance.Tests.Services;

internal sealed class UserServiceTests : EndpointsTestsBase
{
    [Test]
    public async Task DisableAsync_refuses_the_last_active_user(CancellationToken cancellationToken)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserService>();
        var alice = await CreateUserAsync(users, "alice", cancellationToken);
        var bob = await CreateUserAsync(users, "bob", cancellationToken);

        var disableAlice = await users.DisableAsync(alice, bob, cancellationToken);
        var disableBob = await users.DisableAsync(bob, alice, cancellationToken);

        await Assert.That(disableAlice.IsSuccess).IsTrue();
        await Assert.That(disableBob.Error?.Code).IsEqualTo(ErrorCodes.UserLastActive);
    }

    [Test]
    public async Task DisableAsync_refuses_the_current_user(CancellationToken cancellationToken)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserService>();
        var alice = await CreateUserAsync(users, "alice", cancellationToken);

        var result = await users.DisableAsync(alice, alice, cancellationToken);

        await Assert.That(result.Error?.Code).IsEqualTo(ErrorCodes.UserCannotDisableSelf);
    }

    private static async Task<UserId> CreateUserAsync(
        IUserService users,
        string name,
        CancellationToken cancellationToken
    )
    {
        var result = await users.CreateAsync(
            new CreateUserInput($"{name}@example.com", "a-long-enough-password", name),
            cancellationToken
        );
        await Assert.That(result.IsSuccess).IsTrue();
        return result.Value!.Id;
    }
}
