namespace Explore.Blazor.Client.Tests.SetupLive;

using System.Net;
using System.Text;
using Explore.Blazor.Client.Services.SetupLive;
using ISLAMU.Wire.Contracts.SetupLive;
using Microsoft.Extensions.Time.Testing;

public sealed partial class SetupLiveAdapterSecurityTests
{
    [Test]
    public async Task ReadinessHalGatesWriteAndGeneratedClientSendsOnlyRequiredAuthority()
    {
        string capability = Capability(17);
        string secretCanary = $"secret-{Guid.CreateVersion7():N}";
        byte[] secret = Encoding.UTF8.GetBytes(secretCanary);
        Guid operationId = Guid.CreateVersion7();
        Guid secondOperationId = Guid.CreateVersion7();
        using var telemetry = new SensitiveTelemetryCapture();
        using var handler = new RecordingHandler();
        handler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            capability,
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        handler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: false));
        handler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: true));
        handler.Enqueue(() => OperationResponse(operationId));
        handler.Enqueue(() => OperationResponse(operationId, HttpStatusCode.OK));
        handler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: true));
        handler.Enqueue(() => OperationResponse(secondOperationId));
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = Target };
        using var adapter = new SetupLiveAdapter(Target, TenantId, client, TokenProvider(), new FakeTimeProvider(Now));
        await EnrollAsync(adapter);
        IReadOnlyList<SetupLiveSecretBindingReadiness> readiness =
            await adapter.GetSecretBindingReadinessAsync(
                CancellationToken.None);
        using var deniedBody = new MemoryStream(secret, writable: false);

        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            adapter.WriteSecretBindingAsync(
                "setup.signing",
                deniedBody,
                CancellationToken.None));
        await Assert.That(deniedBody.Position).IsEqualTo(0);
        await Assert.That(handler.Requests).Count().IsEqualTo(2);

        readiness = await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using var body = new MemoryStream(secret, writable: false);

        SetupLiveSecretBindingOperation operation =
            await adapter.WriteSecretBindingAsync(
                "setup.signing",
                body,
                CancellationToken.None);
        SetupLiveSecretBindingOperation settled =
            await adapter.GetSecretBindingOperationAsync(
                operationId,
                CancellationToken.None);
        _ = await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using var secondBody = new MemoryStream(secret, writable: false);
        SetupLiveSecretBindingOperation secondOperation =
            await adapter.WriteSecretBindingAsync(
                "setup.signing",
                secondBody,
                CancellationToken.None);

        CapturedRequest request = handler.Requests[3];
        CapturedRequest firstReadiness = handler.Requests[1];
        CapturedRequest secondReadiness = handler.Requests[2];
        CapturedRequest thirdReadiness = handler.Requests[5];
        CapturedRequest secondWrite = handler.Requests[6];
        await Assert.That(readiness.Single().CanWrite).IsTrue();
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Put);
        await Assert.That(request.Uri).IsEqualTo(new Uri(
            Target,
            $"api/tenants/{TenantId:D}/setup/enrollments/{EnrollmentId:D}/secret-bindings/setup.signing"));
        await Assert.That(request.ContentType).IsEqualTo(SetupLiveContractMetadata.SecretWriteRequestMediaType);
        await Assert.That(request.Header(SetupLiveContractMetadata.CapabilityHeader))
            .IsEqualTo(capability);
        await AssertCanaryPlacement(
            request,
            capability,
            SetupLiveContractMetadata.CapabilityHeader,
            allowBody: false);
        await AssertCanaryPlacement(request, secretCanary, allowBody: true);
        string enrollmentKey = handler.Requests[0].Header(
            SetupLiveContractMetadata.IdempotencyHeader);
        string writeKey = request.Header(SetupLiveContractMetadata.IdempotencyHeader);
        string secondWriteKey = secondWrite.Header(
            SetupLiveContractMetadata.IdempotencyHeader);
        await AssertUuid7(enrollmentKey);
        await AssertUuid7(writeKey);
        await AssertUuid7(secondWriteKey);
        await Assert.That(new[] { enrollmentKey, writeKey, secondWriteKey }.Distinct())
            .Count().IsEqualTo(3);
        await Assert.That(request.Body).IsEquivalentTo(secret);
        await Assert.That(operation.OperationId).IsEqualTo(operationId);
        await Assert.That(settled.OperationId).IsEqualTo(operationId);
        await Assert.That(secondOperation.OperationId).IsEqualTo(secondOperationId);
        CapturedRequest operationRead = handler.Requests[4];
        await Assert.That(operationRead.Method).IsEqualTo(HttpMethod.Get);
        await Assert.That(operationRead.Uri).IsEqualTo(new Uri(
            Target,
            $"api/tenants/{TenantId:D}/setup/enrollments/{EnrollmentId:D}/secret-binding-operations/{operationId:D}"));
        await Assert.That(operationRead.Header(SetupLiveContractMetadata.CapabilityHeader))
            .IsEqualTo(capability);
        await Assert.That(operationRead.Headers.ContainsKey(
            SetupLiveContractMetadata.IdempotencyHeader)).IsFalse();
        foreach (CapturedRequest readinessRequest in new[]
        {
            firstReadiness,
            secondReadiness,
            thirdReadiness
        })
        {
            await Assert.That(readinessRequest.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(readinessRequest.Uri).IsEqualTo(new Uri(
                Target,
                $"api/tenants/{TenantId:D}/setup/enrollments/{EnrollmentId:D}/secret-bindings/readiness"));
            await Assert.That(readinessRequest.Headers.ContainsKey(
                SetupLiveContractMetadata.IdempotencyHeader)).IsFalse();
        }
        await AssertCanaryPlacement(
            firstReadiness,
            capability,
            SetupLiveContractMetadata.CapabilityHeader);
        await AssertCanaryPlacement(
            secondReadiness,
            capability,
            SetupLiveContractMetadata.CapabilityHeader);
        await AssertCanaryPlacement(
            thirdReadiness,
            capability,
            SetupLiveContractMetadata.CapabilityHeader);
        await AssertCanaryPlacement(
            secondWrite,
            capability,
            SetupLiveContractMetadata.CapabilityHeader);
        await AssertCanaryPlacement(secondWrite, secretCanary, allowBody: true);
        await AssertCanaryPlacement(
            operationRead,
            capability,
            SetupLiveContractMetadata.CapabilityHeader);
        await Assert.That(operation.ToString()).DoesNotContain(capability);
        await Assert.That(operation.ToString()).DoesNotContain(secretCanary);
        await Assert.That(telemetry.Text).DoesNotContain(secretCanary);
    }

    [Test]
    public async Task RefreshAndMalformedReadinessClearNestedAffordances()
    {
        Guid operationId = Guid.CreateVersion7();
        using var refreshHandler = new RecordingHandler();
        refreshHandler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            Capability(47),
            Link(SetupLiveHalRelations.Self),
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        refreshHandler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: true));
        refreshHandler.Enqueue(() => OperationResponse(operationId));
        refreshHandler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.OK,
            Now.AddMinutes(5),
            capability: null,
            Link(SetupLiveHalRelations.Self)));
        using var refreshClient = new HttpClient(refreshHandler, disposeHandler: false) { BaseAddress = Target };
        using var refreshAdapter = new SetupLiveAdapter(
            Target,
            TenantId,
            refreshClient,
            TokenProvider(),
            new FakeTimeProvider(Now));
        await EnrollAsync(refreshAdapter);
        _ = await refreshAdapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using (var firstBody = new MemoryStream([48], writable: false))
        {
            _ = await refreshAdapter.WriteSecretBindingAsync(
                "setup.signing",
                firstBody,
                CancellationToken.None);
        }
        _ = await refreshAdapter.RefreshAsync(CancellationToken.None);
        using var blockedBody = new MemoryStream([49], writable: false);

        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            refreshAdapter.WriteSecretBindingAsync(
                "setup.signing",
                blockedBody,
                CancellationToken.None));
        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            refreshAdapter.GetSecretBindingOperationAsync(
                operationId,
                CancellationToken.None));
        await Assert.That(blockedBody.Position).IsEqualTo(0);
        await Assert.That(refreshHandler.Requests).Count().IsEqualTo(4);

        using var malformedHandler = new RecordingHandler();
        malformedHandler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            Capability(50),
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        malformedHandler.Enqueue(() => JsonResponse(HttpStatusCode.OK, new
        {
            _links = new Dictionary<string, object>(),
            _embedded = new { items = new object?[] { null } }
        }));
        using var malformedClient = new HttpClient(malformedHandler, disposeHandler: false) { BaseAddress = Target };
        using var malformedAdapter = new SetupLiveAdapter(
            Target,
            TenantId,
            malformedClient,
            TokenProvider(),
            new FakeTimeProvider(Now));
        await EnrollAsync(malformedAdapter);

        await Assert.ThrowsAsync<SetupLiveContractViolationException>(
            () => malformedAdapter.GetSecretBindingReadinessAsync(
                CancellationToken.None));
        await Assert.That(malformedAdapter.HasAuthority).IsFalse();
        using var unreadBody = new MemoryStream([51], writable: false);
        await Assert.ThrowsAsync<SetupLiveAuthorityUnavailableException>(() =>
            malformedAdapter.WriteSecretBindingAsync(
                "setup.signing",
                unreadBody,
                CancellationToken.None));
        await Assert.That(unreadBody.Position).IsEqualTo(0);
        await Assert.That(malformedHandler.Requests).Count().IsEqualTo(2);
    }

    [Test]
    public async Task WrongMethodWriteAffordanceNeverReadsOrDispatches()
    {
        using var handler = new RecordingHandler();
        handler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            Capability(20),
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        handler.Enqueue(() => ReadinessResponse(
            "setup.signing",
            canWrite: true,
            writeMethod: "PATCH"));
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = Target };
        using var adapter = new SetupLiveAdapter(Target, TenantId, client, TokenProvider(), new FakeTimeProvider(Now));
        await EnrollAsync(adapter);
        _ = await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using var body = new MemoryStream([31], writable: false);

        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            adapter.WriteSecretBindingAsync(
                "setup.signing",
                body,
                CancellationToken.None));

        await Assert.That(body.Position).IsEqualTo(0);
        await Assert.That(handler.Requests).Count().IsEqualTo(2);
    }

    [Test]
    public async Task WriteRequiresExactReadyBindingEvenWhenAnotherWriteLinkExists()
    {
        (string ResponseKey, string State, string RequestedKey)[] cases =
        [
            ("setup.signing", "ready", "setup.encryption"),
            ("setup.signing", "unavailable", "setup.signing")
        ];

        foreach ((string responseKey, string state, string requestedKey) in cases)
        {
            using var handler = new RecordingHandler();
            handler.Enqueue(() => EnrollmentResponse(
                HttpStatusCode.Created,
                Now.AddMinutes(5),
                Capability(36),
                Link(SetupLiveHalRelations.SecretBindingReadiness)));
            handler.Enqueue(() => ReadinessResponse(
                responseKey,
                canWrite: true,
                state: state));
            using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = Target };
            using var adapter = new SetupLiveAdapter(
                Target,
                TenantId,
                client,
                TokenProvider(),
                new FakeTimeProvider(Now));
            await EnrollAsync(adapter);
            IReadOnlyList<SetupLiveSecretBindingReadiness> readiness =
                await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
            using var body = new MemoryStream([37], writable: false);

            await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
                adapter.WriteSecretBindingAsync(
                    requestedKey,
                    body,
                    CancellationToken.None));

            if (state == "unavailable")
                await Assert.That(readiness.Single().CanWrite).IsFalse();
            await Assert.That(body.Position).IsEqualTo(0);
            await Assert.That(handler.Requests).Count().IsEqualTo(2);
        }
    }

    [Test]
    public async Task MissingOperationReadAffordanceNeverDispatches()
    {
        Guid operationId = Guid.CreateVersion7();
        using var handler = new RecordingHandler();
        handler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            Capability(21),
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        handler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: true));
        handler.Enqueue(() => OperationResponse(
            operationId,
            HttpStatusCode.Accepted,
            canRead: false));
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = Target };
        using var adapter = new SetupLiveAdapter(Target, TenantId, client, TokenProvider(), new FakeTimeProvider(Now));
        await EnrollAsync(adapter);
        _ = await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using var body = new MemoryStream([41], writable: false);
        _ = await adapter.WriteSecretBindingAsync(
            "setup.signing",
            body,
            CancellationToken.None);

        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            adapter.GetSecretBindingOperationAsync(operationId, CancellationToken.None));
        await Assert.That(handler.Requests).Count().IsEqualTo(3);
    }

    [Test]
    public async Task WrongMethodOperationReadAffordanceNeverDispatches()
    {
        Guid operationId = Guid.CreateVersion7();
        using var handler = new RecordingHandler();
        handler.Enqueue(() => EnrollmentResponse(
            HttpStatusCode.Created,
            Now.AddMinutes(5),
            Capability(23),
            Link(SetupLiveHalRelations.SecretBindingReadiness)));
        handler.Enqueue(() => ReadinessResponse("setup.signing", canWrite: true));
        handler.Enqueue(() => OperationResponse(
            operationId,
            operationMethod: "POST"));
        using var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = Target };
        using var adapter = new SetupLiveAdapter(Target, TenantId, client, TokenProvider(), new FakeTimeProvider(Now));
        await EnrollAsync(adapter);
        _ = await adapter.GetSecretBindingReadinessAsync(CancellationToken.None);
        using var body = new MemoryStream([43], writable: false);
        _ = await adapter.WriteSecretBindingAsync(
            "setup.signing",
            body,
            CancellationToken.None);

        await Assert.ThrowsAsync<SetupLiveAffordanceUnavailableException>(() =>
            adapter.GetSecretBindingOperationAsync(operationId, CancellationToken.None));
        await Assert.That(handler.Requests).Count().IsEqualTo(3);
    }
}
