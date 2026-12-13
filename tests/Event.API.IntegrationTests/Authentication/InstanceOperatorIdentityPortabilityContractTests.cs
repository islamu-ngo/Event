using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.ConfigurationManifest.Application;
using Explore.Application.Features.ConfigurationManifest.Requests.Commands;
using Explore.Application.Responses;
using Explore.Domain;
using Explore.Domain.Settings.Documents.Payloads;
using ISLAMU.Wire.Contracts.ConfigurationPortability;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Event.Api.IntegrationTests.Authentication;

[NotInParallel]
public sealed class InstanceOperatorIdentityPortabilityContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Test]
    public async Task ExportImportPreservesTargetAuthorityRotatesRevisionAndAuditsOnlyDigests()
    {
        await using var target = await Scenario.CreateAsync();
        await target.SeedAsync();
        var before = await target.ExportAsync();
        var stored = await target.DocumentAsync();
        var source = Manifest(stored! with { OperatorId = Guid.CreateVersion7(), LegalName = "Replacement Association" });
        using var response = await target.ImportAsync(source, before.RevisionHash);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        var result = await ReadResultAsync(response);
        await Assert.That(result.IsSuccess).IsTrue();
        var after = await target.ExportAsync();
        await Assert.That(after.Document.GetProperty("legalName").GetString()).IsEqualTo("Replacement Association");
        await Assert.That(result.Id!.OperatorId).IsEqualTo(stored.OperatorId!.Value);
        await Assert.That(result.Id.Revision).IsNotEqualTo(stored.Revision!.Value);
        await Assert.That(result.Id.PaidCommerce.IsReady).IsTrue();
        var events = await target.EventsAsync();
        await Assert.That(events.Count).IsEqualTo(1);
        var message = events.Single();
        var audit = JsonSerializer.Deserialize<OperatorIdentityImportAudit>(message.Payload!)!;
        await Assert.That(audit.ActorUserId).IsEqualTo(target.Fixture.Actor);
        await Assert.That(message.EventType).IsEqualTo(OperatorIdentityImportAudit.EventType);
        await Assert.That(audit.ExpectedRevisionHash).IsEqualTo(before.RevisionHash);
        await Assert.That(audit.ContentDigest).IsEqualTo(source.ContentDigest);
        await Assert.That(audit.CommittedRevision).IsEqualTo(result.Id.Revision);
        await Assert.That(JsonSerializer.Serialize(audit).Contains("Replacement", StringComparison.Ordinal)).IsFalse();
    }

    [Test]
    public async Task InvalidLegalIdentityCannotReplaceCurrentDocumentOrEmitSuccessAudit()
    {
        await using var target = await Scenario.CreateAsync();
        await target.SeedAsync();
        var before = await target.ExportAsync();
        var candidate = (await target.DocumentAsync())!;
        InstanceOperatorIdentitySettings[] invalid =
        [
            candidate with { LegalName = null }, candidate with { PublicContactEmail = "invalid-address" },
            candidate with { RegistrationIdentifier = "" }, candidate with { JurisdictionCountryCode = "ZZ" },
            candidate with { TermsUrl = null }
        ];
        foreach (var value in invalid)
        {
            using var response = await target.ImportAsync(Manifest(value), before.RevisionHash);
            await Assert.That(response.IsSuccessStatusCode).IsFalse();
            await Assert.That((await target.ExportAsync()).ContentDigest).IsEqualTo(before.ContentDigest);
        }
        await Assert.That(await target.EventsAsync()).IsEmpty();
    }

    [Test]
    public async Task StaleRevisionAndCompetingImportsCannotOverwriteWinningDocument()
    {
        await using var target = await Scenario.CreateAsync();
        await target.SeedAsync();
        var before = await target.ExportAsync();
        var manifest = Manifest((await target.DocumentAsync())! with { LegalName = "Winning Association" });
        using var first = target.Fixture.CreateClient();
        using var second = target.Fixture.CreateClient();
        await target.Fixture.AuthorizeAsync(first);
        await target.Fixture.AuthorizeAsync(second);
        var request = new ImportInstanceOperatorIdentityCommand(manifest, before.RevisionHash);
        var attempts = new[]
        {
            first.PostAsJsonAsync("/api/instance-operator-identity/manifest/import", request),
            second.PostAsJsonAsync("/api/instance-operator-identity/manifest/import", request)
        };
        var responses = await Task.WhenAll(attempts);
        try
        {
            await Assert.That(responses.Count(response => response.StatusCode == HttpStatusCode.OK)).IsEqualTo(1);
            var conflict = responses.Single(response => response.StatusCode != HttpStatusCode.OK);
            await Assert.That(conflict.StatusCode).IsEqualTo(HttpStatusCode.Conflict);
            await Assert.That(conflict.Content.Headers.ContentType!.MediaType).IsEqualTo("application/problem+json");
            await Assert.That(await conflict.Content.ReadAsStringAsync()).Contains("concurrent_update");
            await Assert.That((await target.EventsAsync()).Count).IsEqualTo(1);
            await Assert.That((await target.ExportAsync()).Document.GetProperty("legalName").GetString())
                .IsEqualTo("Winning Association");
        }
        finally { foreach (var response in responses) response.Dispose(); }
    }

    [Test]
    public async Task TamperingOfficialClaimsAndNonAdminCallersFailClosed()
    {
        await using var target = await Scenario.CreateAsync();
        await target.SeedAsync();
        var before = await target.ExportAsync();
        // The wire converter rejects invalid digests on write. Corrupt the serialized request
        // so the test observes rejection by the server, including its response and stored state.
        foreach (var field in new[] { "contentDigest", "revisionHash" })
        {
            var body = JsonSerializer.SerializeToNode(
                new ImportInstanceOperatorIdentityCommand(before, before.RevisionHash), JsonOptions)!;
            body["manifest"]![field] = new string('0', 64);
            using var response = await target.Client.PostAsJsonAsync("/api/instance-operator-identity/manifest/import", body);
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        }
        var official = Manifest((await target.DocumentAsync())! with { IsOfficialInstance = true });
        using var rejected = await target.ImportAsync(official, before.RevisionHash);
        await Assert.That(rejected.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
        await Assert.That((await target.ExportAsync()).RevisionHash).IsEqualTo(before.RevisionHash);
        await using (var context = await target.Fixture.Local.CreateGlobalContextAsync())
        {
            await context.PlatformUserRoles.Where(role => role.UserId == target.Fixture.Actor).ExecuteDeleteAsync();
        }
        using var deniedImport = await target.ImportAsync(before, before.RevisionHash);
        using var deniedExport = await target.Client.GetAsync("/api/instance-operator-identity/manifest");
        await Assert.That(deniedImport.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(deniedExport.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(await target.EventsAsync()).IsEmpty();
        await Assert.That((await target.DocumentAsync())!.IsOfficialInstance).IsFalse();
    }

    [Test]
    public async Task PersistenceFailureRollsBackWithoutAuditAndMissingTargetUsesExplicitRevision()
    {
        await using var target = await Scenario.CreateAsync();
        var source = Manifest(Complete());
        using var fault = await ImportCommitFailure.ObserveAsync(target.Fixture);
        using var failed = await target.ImportAsync(source, OperatorIdentityManifestJson.RevisionHash(null));
        await Assert.That(failed.StatusCode).IsEqualTo(HttpStatusCode.InternalServerError);
        await Assert.That(fault.SawIdentityAndAudit).IsTrue();
        await Assert.That(await target.DocumentAsync()).IsNull();
        await Assert.That(await target.EventsAsync()).IsEmpty();
        using var succeeded = await target.ImportAsync(source, OperatorIdentityManifestJson.RevisionHash(null));
        var result = await ReadResultAsync(succeeded);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Id!.OperatorId).IsNotEqualTo(source.Document.GetProperty("operatorId").GetGuid());
    }

    [Test]
    public async Task AuditPersistenceFailureAfterIdentityWriteRollsBackBothChanges()
    {
        await using var target = await Scenario.CreateAsync();
        await target.SeedAsync();
        var before = await target.ExportAsync();
        using var fault = await ImportCommitFailure.ObserveAsync(target.Fixture);
        using var failed = await target.ImportAsync(
            Manifest((await target.DocumentAsync())! with { LegalName = "Must Roll Back" }), before.RevisionHash);
        await Assert.That(failed.StatusCode).IsEqualTo(HttpStatusCode.InternalServerError);
        await Assert.That(fault.SawIdentityAndAudit).IsTrue();
        await Assert.That((await target.ExportAsync()).ContentDigest).IsEqualTo(before.ContentDigest);
        await Assert.That(await target.EventsAsync()).IsEmpty();
    }

    private static async Task<BaseCommandResponse<InstanceOperatorIdentitySavedDocumentDto>> ReadResultAsync(
        HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<BaseCommandResponse<InstanceOperatorIdentitySavedDocumentDto>>())!;

    private static OperatorIdentityManifest Manifest(InstanceOperatorIdentitySettings settings) =>
        OperatorIdentityManifestJson.Create(JsonSerializer.SerializeToElement(settings, JsonOptions));

    private static InstanceOperatorIdentitySettings Complete() => new()
    {
        OperatorId = Guid.CreateVersion7(),
        Revision = Guid.CreateVersion7(),
        PublicName = "Independent Operator",
        LegalName = "Independent ASBL",
        OperatorKindCode = "registered_organization",
        JurisdictionCountryCode = "BE",
        RegistrationIdentifier = "BE 0123.456.789",
        PublicContactEmail = "contact@example.test",
        WebsiteUrl = "https://example.test",
        LegalNoticeUrl = "https://example.test/legal",
        TermsUrl = "https://example.test/terms",
        PrivacyUrl = "https://example.test/privacy",
        OfficialOrigin = "https://example.test",
        IsOfficialInstance = false
    };

    private sealed class Scenario(OperatorIdentityHttpMigrationFixture fixture, HttpClient client) : IAsyncDisposable
    {
        internal OperatorIdentityHttpMigrationFixture Fixture => fixture;
        internal HttpClient Client => client;
        internal static async Task<Scenario> CreateAsync()
        {
            var fixture = await OperatorIdentityHttpMigrationFixture.CreateAsync();
            HttpClient? client = null;
            try
            {
                client = fixture.CreateClient();
                await fixture.AuthorizeAsync(client);
                return new(fixture, client);
            }
            catch
            {
                client?.Dispose();
                await fixture.DisposeAsync();
                throw;
            }
        }
        internal async Task SeedAsync()
        {
            var request = JsonSerializer.Deserialize<SaveInstanceOperatorIdentityRequestDto>(
                JsonSerializer.Serialize(Complete(), JsonOptions), JsonOptions)!;
            var result = await fixture.SaveAsync(request);
            await Assert.That(result.IsSuccess).IsTrue();
        }
        internal Task<HttpResponseMessage> ImportAsync(OperatorIdentityManifest manifest, string expectedRevision) =>
            client.PostAsJsonAsync("/api/instance-operator-identity/manifest/import",
                new ImportInstanceOperatorIdentityCommand(manifest, expectedRevision));
        internal async Task<OperatorIdentityManifest> ExportAsync()
        {
            using var response = await client.GetAsync("/api/instance-operator-identity/manifest");
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
            return (await response.Content.ReadFromJsonAsync<OperatorIdentityManifest>())!;
        }
        internal async Task<InstanceOperatorIdentitySettings?> DocumentAsync()
        {
            await using var context = await fixture.Local.CreateGlobalContextAsync();
            string? value = await context.SystemSettings.Where(row =>
                row.SettingKey == Explore.Application.Settings.InstanceOperatorIdentitySettingKeys.OperatorIdentity)
                .Select(row => row.Value).SingleOrDefaultAsync();
            return value is null ? null : JsonSerializer.Deserialize<InstanceOperatorIdentitySettings>(value, JsonOptions);
        }
        internal async Task<List<OutboxMessage>> EventsAsync()
        {
            await using var context = await fixture.Local.CreateGlobalContextAsync();
            return await context.OutboxMessages.AsNoTracking()
                .Where(row => row.EventType == OperatorIdentityImportAudit.EventType).ToListAsync();
        }
        public async ValueTask DisposeAsync() { client.Dispose(); await fixture.DisposeAsync(); }
    }

    // The global writer uses independent options. Observe only the selected SQLite clone,
    // after the identity and audit have been saved and before the physical commit.
    internal sealed class ImportCommitFailure : IObserver<DiagnosticListener>,
        IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly string _database;
        private readonly IDisposable _all;
        private readonly List<IDisposable> _listeners = [];
        private bool _disposed;
        private int _injected;

        private ImportCommitFailure(string database)
        {
            _database = database;
            _all = DiagnosticListener.AllListeners.Subscribe(this);
        }

        internal bool SawIdentityAndAudit => Volatile.Read(ref _injected) != 0;

        internal static async Task<ImportCommitFailure> ObserveAsync(OperatorIdentityHttpMigrationFixture fixture)
        {
            await using var db = await fixture.Local.CreateGlobalContextAsync();
            await db.Database.OpenConnectionAsync();
            var path = db.Database.GetDbConnection().DataSource;
            if (!Path.IsPathFullyQualified(path))
                throw new InvalidOperationException("Import failure injection requires a private SQLite file.");
            return new(path);
        }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name != DbLoggerCategory.Name) return;
            lock (_listeners)
                if (!_disposed) _listeners.Add(listener.Subscribe(this,
                    name => name == RelationalEventId.TransactionCommitting.Name));
        }

        public void OnNext(KeyValuePair<string, object?> entry)
        {
            if (SawIdentityAndAudit || entry.Value is not TransactionEventData { Context: { } context } data
                || data.Transaction.Connection is not { } connection || connection.DataSource != _database)
                return;
            var setting = context.Model.FindEntityType(typeof(SystemSetting));
            var outbox = context.Model.FindEntityType(typeof(OutboxMessage));
            if (setting is null || outbox is null) return;
            using var command = connection.CreateCommand();
            command.Transaction = data.Transaction;
            command.CommandText = $"SELECT (SELECT COUNT(*) FROM \"{setting.GetTableName()}\" WHERE setting_key = @key)"
                + $" + (SELECT COUNT(*) FROM \"{outbox.GetTableName()}\" WHERE event_type = @event)";
            var key = command.CreateParameter();
            key.ParameterName = "@key";
            key.Value = Explore.Application.Settings.InstanceOperatorIdentitySettingKeys.OperatorIdentity;
            command.Parameters.Add(key);
            var type = command.CreateParameter();
            type.ParameterName = "@event";
            type.Value = OperatorIdentityImportAudit.EventType;
            command.Parameters.Add(type);
            if (command.ExecuteScalar() is 2L && Interlocked.Exchange(ref _injected, 1) == 0)
                throw new IOException("Reject durability after actual identity and import audit writes.");
        }

        public void OnCompleted() { }
        public void OnError(Exception error) => throw new InvalidOperationException("Import observation failed.", error);

        public void Dispose()
        {
            _all.Dispose();
            lock (_listeners)
            {
                _disposed = true;
                foreach (var listener in _listeners) listener.Dispose();
            }
        }
    }
}
