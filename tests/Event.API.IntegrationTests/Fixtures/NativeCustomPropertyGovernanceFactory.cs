using System.Data.Common;
using Explore.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Api.IntegrationTests.Fixtures;

internal sealed class NativeCustomPropertyGovernanceFactory : SignedHumanWebApplicationFactory
{
    public ReportReadInterceptor Reads { get; } = new();

    public static async Task<NativeCustomPropertyGovernanceFactory> CreateAsync()
    {
        var factory = new NativeCustomPropertyGovernanceFactory();
        factory.AdditionalConfiguration["Authorization:Provider"] = "local";
        factory.AdditionalConfiguration["Testing:DisableDeploymentModeCache"] = "true";
        try
        {
            await factory.InitializeDatabaseAsync();
            return factory;
        }
        catch
        {
            await factory.DisposeAsync();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.ConfigureDbContext<ExploreDbContext>(
            options => options.AddInterceptors(Reads), ServiceLifetime.Singleton));
    }

    internal sealed class ReportReadInterceptor : DbCommandInterceptor
    {
        public bool Fail { get; set; }
        public bool Block { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if ((Fail || Block) && command.CommandText.Contains("custom_property_definitions", StringComparison.Ordinal))
            {
                Entered.TrySetResult();
                if (Fail)
                    throw new InvalidOperationException("governance-read-fault-sentinel");
                await _release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
