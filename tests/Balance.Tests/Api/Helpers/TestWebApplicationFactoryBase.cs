using Balance.Services.Suggestions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Quartz;
using TUnit.AspNetCore;

namespace Balance.Tests.Api.Helpers;

/// <summary>
/// Boots the real host for tests without the job scheduler: background work that the running
/// app hands to Quartz happens inline within the request instead, so tests observe it.
/// </summary>
internal abstract class TestWebApplicationFactoryBase : TestWebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment("IntegrationTest");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISchedulerFactory>();
            foreach (
                var scheduler in services
                    .Where(d => d.ImplementationType == typeof(QuartzHostedService))
                    .ToList()
            )
                services.Remove(scheduler);
            services.RemoveAll<ISuggestionIndexRebuildTrigger>();
            services.AddScoped<
                ISuggestionIndexRebuildTrigger,
                InlineSuggestionIndexRebuildTrigger
            >();
        });
    }
}
