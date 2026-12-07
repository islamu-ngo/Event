using System.Runtime.CompilerServices;
using Event.Persistence.IntegrationTests.Fixtures;
using Event.Testing.Persistence;
using Explore.Persistence.Database;
using Explore.Tests.Shared.Settings;
using Microsoft.Extensions.DependencyInjection;
using TUnit.Core;

namespace Explore.Infrastructure.Tests.Infrastructure;

/// <summary>
/// Settings fixtures boot an API host for every authenticated settings write, so one test process builds hundreds
/// of hosts. A disposed host that something process-wide still references keeps its whole service graph in memory,
/// and the run grows until the operating system kills the test process.
/// </summary>
public sealed class AuthenticatedSettingsHostLifetimeTests
{
    private const int Hosts = 3;

    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task AuthenticatedSettingsFixture_WhenDisposed_ReleasesItsApiHost()
    {
        await using SmtpSettingsDatabase database = await SmtpSettingsDatabase.CreateAsync(DatabaseTemplate);
        // Two process-wide caches keep the first host that touches them, once per process: OpenTelemetry's
        // self-diagnostics keeps that host's startup context, and EF Core's model keeps the first DbContext its query
        // filters were built against. A warm-up host absorbs that fixed cost, so the test measures what each further
        // host leaves behind.
        await BootAndDisposeAsync(database);
        var hosts = new List<WeakReference>();
        for (int i = 0; i < Hosts; i++)
            hosts.Add(await BootAndDisposeAsync(database));

        for (int round = 0; round < 10 && hosts.Any(host => host.IsAlive); round++)
        {
            await Task.Yield();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(hosts.Count(host => host.IsAlive)).IsEqualTo(0);
    }

    // Not inlined, so no local of the test method can hold the host while it is collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> BootAndDisposeAsync(SmtpSettingsDatabase database)
    {
        // Creating the fixture starts the host and performs a real Local login through its request pipeline.
        await using AuthenticatedSettingsFixture authenticated = await AuthenticatedSettingsFixture.CreateAsync(
            database.Database.Services.GetRequiredService<IGlobalExploreDbContextFactory>(),
            database.Database.Services.GetRequiredService<ITenantExploreDbContextFactory>());
        return new WeakReference(authenticated.HostServices);
    }
}
