
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Event.Testing.Persistence;
using Explore.API.Extensions;
using Explore.Application;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.PrivacyErasure;
using Explore.Application.Contracts.Services;
using Explore.Application.Contracts.Services.Registration;
using Explore.Application.DTOs.RegistrationOrders;
using Explore.Application.Features.RegistrationOrders.Commands;
using Explore.Application.Features.RegistrationOrders.Requests.Commands;
using Explore.Application.DTOs.Event;
using Explore.Application.Telemetry;
using Explore.Domain;
using Explore.Domain.Enums;
using Explore.Infrastructure;
using Explore.Infrastructure.Secrets;
using Explore.Persistence;
using Explore.Persistence.Privacy.ErasureAuthority;
using Explore.Persistence.Privacy.ErasureAuthority.Repositories;
using Explore.Application.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Explore.ServiceDefaults.Secrets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Event.Persistence.IntegrationTests.Fixtures;

internal sealed class EventVisitorCapabilitySqliteFixture : IAsyncDisposable, ITenantContext
{
    private readonly string _path;
    private readonly TestDatabase? _database;
    private TestDatabase? _privacy;

    private EventVisitorCapabilitySqliteFixture(TestDatabase? database = null)
    {
        _database = database;
        _path = database?.DatabasePath ?? Path.Combine(Path.GetTempPath(), $"event-visitor-{Guid.CreateVersion7():N}.db");
    }

    private ServiceProvider _provider = null!;
    private IServiceCollection _services = null!;
    private ExploreDbContext? _seedContext;
    private AsyncServiceScope _scope;
    public Guid TenantId { get; } = Guid.CreateVersion7();
    internal Guid UserId { get; } = Guid.CreateVersion7();
    internal Guid ActorId { get; private set; } = Guid.CreateVersion7();
    internal IServiceProvider Services => _scope.ServiceProvider;
    internal ExploreDbContext Context => _seedContext ?? Services.GetRequiredService<ExploreDbContext>();
    internal string DatabasePath => _path;

    internal AsyncServiceScope CreateScope() => _provider.CreateAsyncScope();

    internal ServiceProvider CreateReplica() =>
        _services.BuildIsolatedServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    internal ServiceProvider CreateReplica(ITenantContext tenantContext)
    {
        IServiceCollection replica = new ServiceCollection();
        foreach (ServiceDescriptor descriptor in _services)
            replica.Add(descriptor);
        replica.RemoveAll<ITenantContext>();
        replica.AddSingleton(tenantContext);
        return replica.BuildIsolatedServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    internal static Task<EventVisitorCapabilitySqliteFixture> CreateAsync(
        Action<IServiceCollection>? configureServices = null) =>
        CreateSqliteAsync(configureServices, authenticateLocalOrganizer: false);

    internal static Task<EventVisitorCapabilitySqliteFixture> CreateAuthenticatedAsync(
        Action<IServiceCollection> configureServices) =>
        CreateSqliteAsync(configureServices, authenticateLocalOrganizer: true);

    private static async Task<EventVisitorCapabilitySqliteFixture> CreateSqliteAsync(
        Action<IServiceCollection>? configureServices, bool authenticateLocalOrganizer)
    {
        var fixture = new EventVisitorCapabilitySqliteFixture(await PersistenceTestDatabases.CloneAsync());
        try
        {
            await using (var setup = await fixture._database!.CreateGlobalContextAsync())
                await EmailDispatchSqliteFixture.EnableInstanceEmailAsync(setup);
            return await CreateAsync(fixture, new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:Database"] = fixture._path,
            }, configureServices, authenticateLocalOrganizer);
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    internal static async Task<EventVisitorCapabilitySqliteFixture> CreatePostgreSqlAsync(
        string connectionString,
        Action<IServiceCollection>? configureServices = null,
        Action<IDictionary<string, string?>>? configureDatabase = null,
        Func<ITenantContext, ExploreDbContext>? createSeedContext = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        var fixture = new EventVisitorCapabilitySqliteFixture();
        var database = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "PostgreSql",
            ["Database:Host"] = connection.Host,
            ["Database:Port"] = connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Database:Database"] = connection.Database,
            ["Database:Schema"] = connection.SearchPath,
            ["Database:Runtime:Username"] = connection.Username,
            ["Database:Runtime:Password"] = connection.Password,
            ["Database:TlsMode"] = "Disabled",
        };
        try
        {
            configureDatabase?.Invoke(database);
            if (createSeedContext is not null)
            {
                fixture._seedContext = createSeedContext(fixture);
                await fixture._seedContext.Database.OpenConnectionAsync();
            }
            return await CreateAsync(fixture, database, configureServices);
        }
        catch
        {
            await fixture.DisposeAsync();
            throw;
        }
    }

    private static async Task<EventVisitorCapabilitySqliteFixture> CreateAsync(
        EventVisitorCapabilitySqliteFixture fixture,
        Dictionary<string, string?> databaseConfiguration,
        Action<IServiceCollection>? configureServices,
        bool authenticateLocalOrganizer = false)
    {
        databaseConfiguration["Authentication:Provider"] = "Local";
        databaseConfiguration["SecretProvider:Provider"] = "Environment";
        if (authenticateLocalOrganizer)
            await fixture.ConfigureLocalOrganizerAsync(databaseConfiguration);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(databaseConfiguration).Build();
        var services = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Production
        }).Services;
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHybridCache();
        services.AddMetrics();
        services.AddSingleton<ProjectionMetrics>();
        services.AddSingleton<BusinessMetrics>();
        services.Configure<InstanceOperatorIdentityOptions>(options =>
        {
            options.OperatorId = Guid.CreateVersion7();
            options.PublicName = "Fixture operator";
            options.LegalName = "Fixture operator ASBL";
            options.OfficialOrigin = "https://example.test";
            options.OperatorKindCode = "registered_organization";
            options.JurisdictionCountryCode = "BE";
            options.RegistrationIdentifier = "BE 0123.456.789";
            options.PublicContactEmail = "contact@example.test";
            options.WebsiteUrl = "https://example.test";
            options.LegalNoticeUrl = "https://example.test/legal";
            options.TermsUrl = "https://example.test/terms";
            options.PrivacyUrl = "https://example.test/privacy";
        });
        services.ConfigureApplicationServices(configuration);
        var webEnvironment = Substitute.For<IWebHostEnvironment>();
        webEnvironment.EnvironmentName.Returns(Environments.Production);
        services.AddSingleton(webEnvironment);
        services.AddApiAuthentication(configuration, webEnvironment, skipAuthorityWarmup: true);
        services.ConfigureInfrastructureServices(configuration);
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(fixture._path + "-keys"))
            .SetApplicationName("islamu-event");
        services.AddSingleton(_ => SecretAuthorityAcquisition.OpenLocal(
            SecretAuthoritySelection.Select(configuration, "Testing", SecretConsumerRole.Api),
            testingAuthority: configuration));
        services.AddNativeSecretResolution();
        services.ConfigurePersistenceServices(configuration, skipLookupCacheInitializer: true);
        services.AddSingleton<ITenantContext>(fixture);
        services.AddSingleton<IHttpContextAccessor>(new FixtureHttpContextAccessor
        {
            HttpContext = authenticateLocalOrganizer ? new DefaultHttpContext() : new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, fixture.UserId.ToString())], "fixture"))
            }
        });
        fixture._privacy = await PersistenceTestDatabases.CloneAsync();
        var authorityOptions = TestDbContextOptions.Create<EmbeddedPrivacyErasureAuthorityDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = fixture._privacy.DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false
            }.ToString()).UseSnakeCaseNamingConvention().Options;
        var authorityFactory = new FixtureAuthorityFactory(authorityOptions);
        services.AddScoped(provider => new EmbeddedPrivacyErasureAuthorityRepository(
            authorityFactory, provider.GetRequiredService<TimeProvider>(), Options.Create(new PrivacyErasureOptions())));
        services.AddScoped<IPrivacyIdentityFenceAuthority>(provider =>
            provider.GetRequiredService<EmbeddedPrivacyErasureAuthorityRepository>());
        services.AddScoped<IPrivacyErasureAuthority>(provider =>
            provider.GetRequiredService<EmbeddedPrivacyErasureAuthorityRepository>());
        services.AddScoped<IRegistrationCreationPrincipal, FixtureCreationPrincipal>();
        configureServices?.Invoke(services);
        fixture._services = services;
        fixture._provider = fixture.CreateReplica();
        fixture._scope = fixture._provider.CreateAsyncScope();
        if (authenticateLocalOrganizer)
            fixture.Services.GetRequiredService<Explore.Application.Contracts.Services.ITenantContextAccessor>()
                .SetTenant(fixture.TenantId);
        var receipt = authenticateLocalOrganizer
            ? await NativeDraftGraphAuthentication.CreatePendingAsync(fixture.Services, fixture.UserId)
            : null;
        if (receipt is not null)
            fixture.ActorId = receipt.PersonalActorId;
        var now = fixture.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        fixture.Context.Tenants.Add(new Tenant
        {
            Id = fixture.TenantId,
            FullName = "Visitor authority",
            Slug = $"visitor-{fixture.TenantId:N}",
            TenantStatusId = (int)TenantStatusEnum.Active,
            TenantStatus = null!
        });
        fixture.Context.Users.Add(new User
        {
            Id = fixture.UserId,
            Pii = new UserPii
            {
                Email = receipt is null ? string.Empty : NativeDraftGraphAuthentication.Email(fixture.UserId),
                FirstName = "Visitor",
                LastName = "Operator"
            },
            EmailVerified = receipt is not null,
            CreatedAt = now
        });
        if (receipt is not null)
            fixture.Context.UserExternalLogins.Add(new UserExternalLogin
            {
                Id = receipt.ExternalLoginId,
                UserId = fixture.UserId,
                User = null!,
                AuthenticationProviderId = (int)AuthenticationProviderKind.Local,
                AuthenticationProvider = null!,
                ProviderKey = fixture.UserId.ToString("D")
            });
        fixture.Context.Actors.Add(new Actor
        {
            Id = fixture.ActorId,
            ActorTypeId = (int)ActorTypeEnum.User,
            ActorType = null!,
            UserId = fixture.UserId,
            Pii = new ActorPii { DisplayName = "Visitor operator" },
            CreatedAt = now
        });
        fixture.Context.TenantUsers.Add(new TenantUser
        {
            Id = Guid.CreateVersion7(),
            TenantId = fixture.TenantId,
            Tenant = null!,
            UserId = fixture.UserId,
            User = null!,
            ActorId = fixture.ActorId,
            StatusId = (int)TenantUserStatusEnum.Active,
            JoinedAt = now,
            CreatedAt = now
        });
        await fixture.Context.SaveChangesAsync();
        fixture.Context.ChangeTracker.Clear();
        if (receipt is not null)
        {
            string token = await NativeDraftGraphAuthentication.ActivateAndLoginAsync(fixture.Services, receipt);
            await NativeDraftGraphAuthentication.AuthenticateRequestAsync(fixture.Services, token, fixture.UserId);
        }
        return fixture;
    }

    private async Task ConfigureLocalOrganizerAsync(Dictionary<string, string?> configuration)
    {
        string jwt = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        configuration["Authentication:Local:JwtKey"] = jwt;
        configuration["AUTHENTICATION_LOCAL_JWT_KEY"] = jwt;
        configuration["Authentication:Local:AccessTokenLifetimeMinutes"] = "60";
        configuration["Authorization:Provider"] = "Local";
        configuration["IdentityDatabase:Topology"] = "Colocated";
        configuration["PRIVACY_ERASURE_IDENTITY_FENCE_KEY_ID"] = Guid.CreateVersion7().ToString("N");
        configuration["PRIVACY_ERASURE_IDENTITY_FENCE_KEY"] =
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        byte[] blocklist = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            Revision = Guid.CreateVersion7().ToString("N"),
            Source = "Runtime-generated Local organizer fixture",
            License = "Project-owned test data",
            Passwords = new[] { Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) }
        });
        string blocklistPath = _path + "-passwords.json";
        await File.WriteAllBytesAsync(blocklistPath, blocklist);
        configuration["Authentication:Local:PasswordBlocklistPath"] = blocklistPath;
        configuration["Authentication:Local:PasswordBlocklistSha256"] =
            Convert.ToHexString(SHA256.HashData(blocklist));
    }

    internal Task<TResponse> ExecuteAsync<TCommand, TResponse>(TCommand command)
        where TCommand : ICommand<TResponse> =>
        ExecuteCommandAsync<TCommand, TResponse>(command);

    internal Task<TResponse> ExecuteCommandAsync<TCommand, TResponse>(TCommand command)
        where TCommand : ICommand<TResponse> =>
        Services.GetRequiredService<ICommandHandler<TCommand, TResponse>>().ExecuteAsync(command, CancellationToken.None);

    internal Task<TResponse> ExecuteQueryAsync<TQuery, TResponse>(TQuery query)
        where TQuery : IQuery<TResponse> =>
        Services.GetRequiredService<IQueryHandler<TQuery, TResponse>>().QueryAsync(query, CancellationToken.None);

    internal async Task<Explore.Domain.Event> SeedEventAsync(bool accountRequired = false, bool published = false)
    {
        var now = Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var entity = new Explore.Domain.Event(published ? EventStatusEnum.Published : EventStatusEnum.Draft)
        {
            Id = Guid.CreateVersion7(),
            Title = "Visitor gate event",
            TenantId = TenantId,
            Tenant = null!,
            ActorId = ActorId,
            Actor = null!,
            OrganizerActorId = ActorId,
            EventProvenanceTypeId = (int)EventProvenanceTypeEnum.OrganizerCreated,
            VisibilityTypeId = (int)VisibilityTypeEnum.Public,
            VisibilityType = null!,
            EventFormatId = (int)EventFormatEnum.Local,
            EventFormat = null!,
            EventStatus = null!,
            SessionCount = 1,
            FirstSessionStartUtc = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero),
            LastSessionEndUtc = new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero),
            CreatedAt = now
        };
        ConfigureEventParticipationDto participation = Participation(accountRequired);
        entity.ParticipationConfiguration = EventParticipationConfiguration.Create(entity.Id, TenantId,
            participation.ParticipationHandlingModeId, participation.AdvanceRegistrationObligationId,
            participation.IdentityAccessModeId, participation.GuestRecoveryPolicy, now);
        Context.Events.Add(entity);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return entity;
    }

    internal async Task<(Guid CatalogId, Guid TicketId)> SeedTicketAsync(Guid eventId, int ticketCount = 1)
    {
        var catalog = EventTicketCatalogVersion.Create(TenantId, eventId, "USD", 1);
        var pool = EventCapacityPool.Create(TenantId, eventId, "Native allocation", 10, 900,
            CapacityHoldPolicyEnum.TimedHoldOnSelection, CapacityOversellPolicyEnum.Disallow, true);
        var ticket = EventTicketType.Create(Guid.CreateVersion7(), TenantId, catalog.Id, "Free admission", "USD",
            TicketPricingModeEnum.Free, null, null, null, ParticipantDataCollectionModeEnum.None, pool.Id,
            null, null, false, false, null, null, null, null);
        catalog.AddTicketType(ticket, pool);
        catalog.AddEntitlement(ticket, TicketTypeEntitlement.CreateForEvent(ticket.Id, TenantId, eventId, 1));
        for (int index = 1; index < ticketCount; index++)
        {
            var additional = EventTicketType.Create(Guid.CreateVersion7(), TenantId, catalog.Id, $"Free admission {index}", "USD",
                TicketPricingModeEnum.Free, null, null, null, ParticipantDataCollectionModeEnum.None, pool.Id,
                null, null, false, false, null, null, null, null);
            catalog.AddTicketType(additional, pool);
            catalog.AddEntitlement(additional, TicketTypeEntitlement.CreateForEvent(additional.Id, TenantId, eventId, 1));
        }
        catalog.Publish();
        Context.AddRange(catalog, pool);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return (catalog.Id, ticket.Id);
    }

    // The API owns normalized request identity. This native lane supplies an opaque trusted digest and
    // tests the real protected-envelope/typed-command boundary rather than reimplementing HTTP hashing.
    internal async Task<GuestAllocationProof> IssueGuestProofAsync(StartGuestRegistrationOrderCommand request)
    {
        var binding = new AnonymousRegistrationChallengeBinding(TenantId, request.EventId,
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), Guid.CreateVersion7().ToString("N"));
        var challenge = Services.GetRequiredService<IAnonymousRegistrationChallengeService>().Issue(binding, 16);
        string nonce = Solve(challenge);
        var proof = new GuestAllocationProof(request, binding, challenge, nonce);
        return proof with { Request = await ValidateGuestProofAsync(Services, proof) };
    }

    internal static async Task<StartGuestRegistrationOrderCommand> ValidateGuestProofAsync(
        IServiceProvider services, GuestAllocationProof proof)
    {
        var authority = await services.GetRequiredService<ICommandHandler<ConsumeAnonymousRegistrationChallengeCommand,
            AnonymousRegistrationChallengeAuthority?>>().ExecuteAsync(new(proof.Request.EventId,
                proof.Binding.NormalizedRequestDigest, proof.Binding.IdempotencyKey,
                proof.Challenge.ProtectedChallenge, proof.Nonce, proof.Request), CancellationToken.None);
        return proof.Request with
        {
            ChallengeAuthority = authority ?? throw new InvalidOperationException("Native proof validation failed.")
        };
    }

    private static string Solve(AnonymousRegistrationChallengeDto challenge)
    {
        // Client work at the protocol's supported minimum difficulty, never a server-side bypass.
        for (ulong candidate = 0; candidate < ulong.MaxValue; candidate++)
        {
            string nonce = candidate.ToString("x16", CultureInfo.InvariantCulture);
            byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(
                "islamu-event:anonymous-registration:v1\n" + challenge.ProtectedChallenge + "\n" + nonce));
            if (digest[0] == 0 && digest[1] == 0) return nonce;
        }

        throw new InvalidOperationException("No proof nonce exists.");
    }

    internal sealed record GuestAllocationProof(StartGuestRegistrationOrderCommand Request,
        AnonymousRegistrationChallengeBinding Binding, AnonymousRegistrationChallengeDto Challenge, string Nonce)
    {
        public override string ToString() => "GuestAllocationProof { Redacted = true }";
    }

    internal static ConfigureEventParticipationDto Participation(bool accountRequired = true) => new()
    {
        ParticipationHandlingModeId = (int)ParticipationHandlingModeEnum.PlatformManaged,
        AdvanceRegistrationObligationId = (int)AdvanceRegistrationObligationEnum.Required,
        IdentityAccessModeId = (int)(accountRequired ? IdentityAccessModeEnum.AccountRequired : IdentityAccessModeEnum.GuestAllowed),
        GuestRecoveryPolicy = accountRequired ? null : GuestRecoveryPolicyEnum.EmailOptional
    };

    private sealed class FixtureHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class FixtureCreationPrincipal(ICurrentUserService current) : IRegistrationCreationPrincipal
    {
        public RegistrationCreationPrincipal? GetCurrent() =>
            current.IsAuthenticated && current.UserId is { } userId && userId != Guid.Empty
                ? new(userId, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("fixture-account"))))
                : null;
    }

    private sealed class FixtureAuthorityFactory(DbContextOptions<EmbeddedPrivacyErasureAuthorityDbContext> options)
        : IDbContextFactory<EmbeddedPrivacyErasureAuthorityDbContext>
    {
        public EmbeddedPrivacyErasureAuthorityDbContext CreateDbContext() => new(options);
    }

    public async ValueTask DisposeAsync()
    {
        if (_seedContext is not null)
            await _seedContext.DisposeAsync();
        if (_provider is not null)
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
        if (_database is not null) await _database.DisposeAsync();
        if (_privacy is not null) await _privacy.DisposeAsync();
        File.Delete(_path + "-passwords.json");
        if (Directory.Exists(_path + "-keys")) Directory.Delete(_path + "-keys", recursive: true);
    }
}
