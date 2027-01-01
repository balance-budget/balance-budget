using Balance.Configuration.Helpers;
using Balance.Configuration.Options;
using Balance.Services.Suggestions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Balance.Services.Jobs;

internal static class JobsServiceCollectionExtensions
{
    public static IServiceCollection AddBalanceJobs(
        this IServiceCollection services,
        IConfiguration configuration
    ) =>
        services
            .AddQuartz(c =>
            {
                var config = configuration.GetSection<JobsOptions>();
                c.ConfigureOptions<QuartzSchedulerOptions>(o =>
                    o.InstanceName = "Balance Scheduler"
                );
                c.ScheduleJobAt<MaintenanceJob>(config.MaintenanceSchedule);
                c.AddJob<SuggestionIndexJob>(j =>
                    j.WithIdentity(SuggestionIndexJob.Key)
                        .StoreDurably()
                        .DisallowConcurrentExecution()
                );
                c.AddTrigger(t => t.ForJob(SuggestionIndexJob.Key).StartNow());
            })
            .AddQuartzHostedService(c =>
            {
                c.WaitForJobsToComplete = true;
                c.AwaitApplicationStarted = true;
            })
            .AddScoped<ISuggestionIndexRebuildTrigger, QuartzSuggestionIndexRebuildTrigger>();
}
