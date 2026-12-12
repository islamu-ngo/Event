using Event.Testing.Persistence;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Infrastructure;
using Explore.Persistence;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Event.Persistence.IntegrationTests.Repositories;

public sealed class HierarchicalSettingsReaderTests
{
    [ClassDataSource<TestDatabaseTemplate>(Shared = SharedType.PerTestSession)]
    public required TestDatabaseTemplate DatabaseTemplate { get; init; }

    [Test]
    public async Task ReaderWithoutHumanWriterPreservesCachedAndAuthoritativeReads()
    {
        await using var database = await DatabaseTemplate.CloneAsync();
        await using var setup = await database.CreateGlobalContextAsync();
        await using var setupScope = database.Services.CreateAsyncScope();
        var emailWriter = setupScope.ServiceProvider.GetRequiredService<IInternalEmailDeliverySettingsWriter>();
        const string smtpKey = GovernanceSettingKeys.Email.SmtpHost;
        var scalar = new SystemSetting
        {
            Id = Guid.CreateVersion7(),
            SettingKey = "reader.regression.scalar",
            Value = "\"original\"",
            ValueType = SettingValueType.String,
            CreatedAt = DateTime.UnixEpoch,
            IsLocked = true
        };
        setup.SystemSettings.Add(scalar);
        await setup.SaveChangesAsync();
        await SetSmtpHostAsync("\"first.invalid\"");

        await using var context = await database.CreateGlobalContextAsync();
        var mutationLock = new RelationalSettingMutationLock(context, new EfCoreUnitOfWork(context));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var services = new ServiceCollection();
        services.AddSingleton<ISystemSettingRepository>(SystemSettingRepository.CreateReadOnly(context, mutationLock));
        services.AddSingleton<ITenantSettingRepository>(TenantSettingRepository.CreateReadOnly(context, mutationLock));
        services.AddSingleton<IOrganizationSettingRepository>(new OrganizationSettingRepository(context));
        services.AddSingleton<IGroupSettingRepository>(new GroupSettingRepository(context));
        services.AddSingleton<IUserPreferenceRepository>(UserPreferenceRepository.CreateReadOnly(context));
        services.AddSingleton<IAtprotoFederationSettingRepository>(
            new AtprotoFederationSettingRepository(context, enrollment: null));
        services.AddSingleton(context);
        services.AddSingleton<IInstanceTenantSettingsReader, InstanceTenantSettingsReader>();
        services.AddSingleton<IMemoryCache>(cache);
        services.AddHierarchicalSettingsReader();
        using var provider = services.BuildIsolatedServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        IHierarchicalSettingsReader reader = scope.ServiceProvider.GetRequiredService<IHierarchicalSettingsReader>();

        await Assert.That(await reader.ResolveAsync<string>(scalar.SettingKey, new SettingContext())).IsEqualTo("original");
        var metadata = await reader.ResolveWithMetadataAsync(scalar.SettingKey, new SettingContext());
        await Assert.That(metadata!.Source).IsEqualTo(SettingSource.SystemLocked);
        await Assert.That(metadata.IsLocked).IsTrue();
        await Assert.That(await reader.ResolveAsync<string>(smtpKey, new SettingContext())).IsEqualTo("first.invalid");

        scalar.Value = "\"updated\"";
        await setup.SaveChangesAsync();
        await SetSmtpHostAsync("\"second.invalid\"");
        await Assert.That(await reader.ResolveAsync<string>(scalar.SettingKey, new SettingContext())).IsEqualTo("original");
        await Assert.That(await reader.ResolveAsync<string>(smtpKey, new SettingContext())).IsEqualTo("second.invalid");
        await Assert.That(await reader.ResolveAsync<string>(scalar.SettingKey,
            new SettingContext(RequireAuthoritativeReads: true))).IsEqualTo("updated");
        // Authoritative reads must not silently replace the ordinary cached snapshot.
        await Assert.That(await reader.ResolveAsync<string>(scalar.SettingKey, new SettingContext())).IsEqualTo("original");
        reader.InvalidateCache();
        await Assert.That(await reader.ResolveAsync<string>(scalar.SettingKey, new SettingContext())).IsEqualTo("updated");
        var batch = await reader.ResolveBatchAsync(["reader.regression.missing", scalar.SettingKey, smtpKey],
            new SettingContext());
        await Assert.That(batch.Count).IsEqualTo(2);
        await Assert.That(batch[0].Key).IsEqualTo(scalar.SettingKey);
        await Assert.That(batch[1].Key).IsEqualTo(smtpKey);
        await Assert.That(await reader.ResolveAsync<string>("reader.regression.missing", new SettingContext())).IsNull();

        async Task SetSmtpHostAsync(string value)
        {
            var result = await emailWriter.ApplyInternalAsync(
                [new(TenantId: null, Key: smtpKey, Kind: EmailDeliverySettingMutationKind.SetValue, Value: value)],
                actorUserId: null);
            await Assert.That(result.Status).IsEqualTo(EmailDeliverySettingsWriteStatus.Applied);
        }
    }
}
