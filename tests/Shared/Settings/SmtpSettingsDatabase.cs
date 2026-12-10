
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Persistence;
using Explore.Application.Contracts.Secrets;
using Explore.Application.Models;
using Explore.Application.Services;
using Explore.Application.Settings;
using Explore.Domain;
using Explore.Domain.Constants;
using Explore.Domain.Enums;
using Explore.Domain.Secrets;
using Explore.Domain.Settings;
using Explore.Infrastructure.Mail;
using Explore.Infrastructure.Services;
using Explore.Persistence;
using Explore.Persistence.Database;
using Explore.Persistence.Repositories;
using Explore.Persistence.Services;
using Event.Testing.Persistence;
using Event.Testing.Persistence.TestData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using NSubstitute.Extensions;

namespace Explore.Tests.Shared.Settings;

/// <summary>
/// SMTP and settings collaborators over one seam clone (<see cref="TestDatabase"/>): the database is provisioned
/// by the production migrator and the context comes from the production global factory.
/// </summary>
internal sealed class SmtpSettingsDatabase : IAsyncDisposable, ITenantContext, IInstanceSystemSettingsReader
{
    private readonly TestDatabase _database;
    private readonly ExploreDbContext _context;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly SystemSettingRepository _systemSettings;
    private readonly TenantSettingRepository _tenantSettings;
    private readonly SecretBindingRepository _bindings;
    private readonly Dictionary<Guid, string> _bindingKeys = [];
    private readonly InternalEmailDeliverySettingsWriter _setupWriter;

    private SmtpSettingsDatabase(TestDatabase database, ExploreDbContext context, Guid tenantId, Guid actorId)
    {
        _database = database;
        _context = context;
        TenantId = tenantId;
        ActorId = actorId;
        MutationLock = new RelationalSettingMutationLock(context, new EfCoreUnitOfWork(context));
        _systemSettings = SystemSettingRepository.CreateReadOnly(context, MutationLock);
        _tenantSettings = TenantSettingRepository.CreateReadOnly(context, MutationLock);
        _bindings = new SecretBindingRepository(context);
        _setupWriter = new InternalEmailDeliverySettingsWriter(context, MutationLock, new EfCoreUnitOfWork(context));
        Settings = new HierarchicalSettingsReader(_systemSettings, _tenantSettings,
            new OrganizationSettingRepository(context), new GroupSettingRepository(context),
            UserPreferenceRepository.CreateReadOnly(context), _cache,
            new AtprotoFederationSettingRepository(context, null));
        Capabilities = new EmailDeliveryCapabilityResolver(Settings, Secrets, _bindings, this);
        Smtp = new SmtpConfigResolver(Capabilities, this, Settings);
        Secrets.ResolveAsync(Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(SecretResolutionResult.Unconfigured);
        Secrets.ResolveTenantBindingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(SecretResolutionResult.Unconfigured);
    }

    public Guid TenantId { get; }
    public Guid ActorId { get; }
    public TestDatabase Database => _database;
    public ExploreDbContext Context => _context;
    public ISettingMutationLock MutationLock { get; }
    public ISecretResolver Secrets { get; } = Substitute.For<ISecretResolver>();
    public IHierarchicalSettingsReader Settings { get; }
    public EmailDeliveryCapabilityResolver Capabilities { get; }
    public ISmtpConfigResolver Smtp { get; }

    async Task<IReadOnlyList<SystemSetting>> IInstanceSystemSettingsReader.ReadAsync(
        IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
        => await _context.SystemSettings.AsNoTracking()
            .Where(row => keys.Contains(row.SettingKey)).ToArrayAsync(cancellationToken);

    /// <summary>Clones <paramref name="template"/> and seeds the SMTP operator and tenant through the builders.</summary>
    public static async Task<SmtpSettingsDatabase> CreateAsync(TestDatabaseTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        TestDatabase database = await template.CloneAsync();
        try
        {
            User actor = await new UserBuilder().WithName("SMTP", "Operator").SaveAsync(database);
            Tenant tenant = await new TenantBuilder().WithFullName("SMTP test tenant").SaveAsync(database);
            ExploreDbContext context = await database.CreateGlobalContextAsync();
            var fixture = new SmtpSettingsDatabase(database, context, tenant.Id, actor.Id);
            await fixture.SetInstanceAsync(GovernanceSettingKeys.Deployment.Mode, "MultiTenant");
            return fixture;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public async Task ConfigureInstanceAsync()
    {
        await SetInstanceAsync(GovernanceSettingKeys.Email.DeliveryEnabled, true);
        await SetInstanceAsync(GovernanceSettingKeys.Email.SmtpHost, "smtp.instance.test");
        await SetInstanceAsync(GovernanceSettingKeys.Email.FromAddress, "events@instance.test");
        await SetInstanceAsync(GovernanceSettingKeys.Email.SmtpSecurity, "StartTls");
        await SetInstanceAsync(GovernanceSettingKeys.Email.SmtpPort, 587);
    }

    public async Task ConfigureTenantAsync()
    {
        await SetInstanceAsync(GovernanceSettingKeys.TenantDelegation.LockSmtp, false);
        await SetTenantAsync(GovernanceSettingKeys.Email.SmtpHost, "smtp.tenant.test");
        await SetTenantAsync(GovernanceSettingKeys.Email.FromAddress, "events@tenant.test");
    }

    public async Task SetInstanceAsync<T>(string key, T value)
    {
        if (EmailDeliverySettingKeys.Contains(key))
            await SetEmailValueAsync(tenantId: null, key, SettingValueSerializer.Serialize(value));
        else
            await SetHumanValueAsync(key, value, tenantId: null);
        Settings.InvalidateCache(SettingScope.Instance);
    }

    public async Task SetTenantAsync<T>(string key, T value)
    {
        if (EmailDeliverySettingKeys.Contains(key))
            await SetEmailValueAsync(TenantId, key, SettingValueSerializer.Serialize(value));
        else
            await SetHumanValueAsync(key, value, TenantId);
        Settings.InvalidateCache(SettingScope.Tenant, TenantId);
    }

    private async Task SetHumanValueAsync<T>(string key, T value, Guid? tenantId)
    {
        string stored = SettingValueSerializer.Serialize(value);
        DateTime now = _database.Time.GetUtcNow().UtcDateTime;
        if (tenantId is { } tenant)
        {
            await using ExploreDbContext writer = await _database.CreateTenantContextAsync(tenant);
            TenantSetting? setting = await writer.TenantSettingOverrides
                .SingleOrDefaultAsync(row => row.TenantId == tenant && row.SettingKey == key);
            if (setting is null)
            {
                writer.TenantSettingOverrides.Add(new TenantSetting
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenant,
                    Tenant = null!,
                    SettingKey = key,
                    Value = stored,
                    IsLocked = false,
                    CreatedBy = ActorId,
                    CreatedAt = now
                });
            }
            else
            {
                setting.Value = stored;
                setting.UpdatedBy = ActorId;
                setting.UpdatedAt = now;
            }
            await writer.SaveChangesAsync();
            return;
        }

        await using (ExploreDbContext writer = await _database.CreateGlobalContextAsync())
        {
            SystemSetting? setting = await writer.SystemSettings
                .SingleOrDefaultAsync(row => row.SettingKey == key);
            if (setting is null)
            {
                SettingDefinition? definition = SettingRegistry.Get(key);
                writer.SystemSettings.Add(new SystemSetting
                {
                    Id = Guid.CreateVersion7(),
                    SettingKey = key,
                    Value = stored,
                    ValueType = definition?.ValueType ?? SettingValueType.String,
                    Description = definition?.Description,
                    Category = definition?.Category ?? "General",
                    CreatedBy = ActorId,
                    CreatedAt = now
                });
            }
            else
            {
                setting.Value = stored;
                setting.UpdatedBy = ActorId;
                setting.UpdatedAt = now;
            }
            await writer.SaveChangesAsync();
        }
    }

    /// <summary>Seeds corrupt persisted state for reader fail-closed tests, not a lawful setting mutation.</summary>
    public async Task SeedCorruptInstanceValueAsync(string key, string storedValue)
    {
        var setting = await _context.SystemSettings.SingleAsync(row => row.SettingKey == key);
        setting.Value = storedValue;
        await _context.SaveChangesAsync();
        Settings.InvalidateCache(SettingScope.Instance);
    }

    // Nonhuman fixture setup deliberately leaves the reader cache intact for freshness tests.
    public async Task SetEmailValueAsync(Guid? tenantId, string key, string value)
    {
        var result = key == GovernanceSettingKeys.Email.DeliveryEnabled && value == "false"
            ? await _setupWriter.DisableInternalAsync(tenantId, actorUserId: null)
            : await _setupWriter.ApplyInternalAsync([new(TenantId: tenantId, Key: key,
                Kind: EmailDeliverySettingMutationKind.SetValue, Value: value)], actorUserId: null);
        if (result.Status is not (EmailDeliverySettingsWriteStatus.Applied or EmailDeliverySettingsWriteStatus.NoChange))
            throw new InvalidOperationException($"SMTP fixture mutation rejected: {result.Status}.");
    }

    public async Task RemoveEmailValueAsync(Guid? tenantId, string key)
    {
        var result = await _setupWriter.ApplyInternalAsync(
            [new(tenantId, key, EmailDeliverySettingMutationKind.Remove)], actorUserId: null);
        result.EnsureAccepted();
    }

    public async Task AddCredentialsAsync(SecretScope scope)
    {
        await AddBindingAsync(SecretDefinitionRegistry.Keys.Smtp.Username, scope);
        await AddBindingAsync(SecretDefinitionRegistry.Keys.Smtp.Password, scope);
    }

    public async Task AddBindingAsync(string key, SecretScope scope)
    {
        var binding = SecretBinding.CreateEnvironmentVariable(key, scope,
            scope == SecretScope.Tenant ? TenantId : null, $"SMTP_TEST_{Guid.CreateVersion7():N}");
        binding.CreatedAt = _database.Time.GetUtcNow().UtcDateTime;
        await _bindings.Create(binding);
        _bindingKeys.Add(binding.Id, key);
    }

    public (string Username, string Password) ResolveCredentials(SecretScope returnedScope, Guid? returnedTenantId,
        Guid? requestedTenantId = null)
    {
        var username = Guid.CreateVersion7().ToString("N");
        var password = Guid.CreateVersion7().ToString("N");
        var expectedTenantId = requestedTenantId ?? returnedTenantId;
        Secrets.Configure().ResolveAsync(Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (call.ArgAt<Guid?>(1) != expectedTenantId)
                    throw new InvalidOperationException("Credentials requested outside transport ownership.");
                var key = call.ArgAt<string>(0);
                return SecretResolutionResult.Resolved(new ResolvedSecret(key,
                    key == SecretDefinitionRegistry.Keys.Smtp.Username ? username : password,
                    SecretSourceType.EnvironmentVariable, returnedScope, returnedTenantId, _database.Time.GetUtcNow()));
            });
        Secrets.Configure().ResolveTenantBindingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (call.ArgAt<Guid>(0) != expectedTenantId)
                    throw new InvalidOperationException("Credentials requested outside transport ownership.");
                var key = _bindingKeys[call.ArgAt<Guid>(1)];
                return SecretResolutionResult.Resolved(new ResolvedSecret(key,
                    key == SecretDefinitionRegistry.Keys.Smtp.Username ? username : password,
                    SecretSourceType.EnvironmentVariable, returnedScope, returnedTenantId, _database.Time.GetUtcNow()));
            });
        return (username, password);
    }

    public void RejectSecretReads()
    {
        Secrets.Configure().ResolveAsync(Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns<SecretResolutionResult>(_ => throw new InvalidOperationException("Secret provider must not be called."));
        Secrets.Configure().ResolveTenantBindingAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<SecretResolutionResult>(_ => throw new InvalidOperationException("Secret provider must not be called."));
    }

    public async ValueTask DisposeAsync()
    {
        _cache.Dispose();
        await _context.DisposeAsync();
        await _database.DisposeAsync();
    }
}
