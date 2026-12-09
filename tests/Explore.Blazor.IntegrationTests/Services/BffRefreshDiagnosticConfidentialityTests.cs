using System.Globalization;
using System.Text.Json;
using Event.Web.BffHosting.Authentication;
using Explore.Blazor.Hosting;
using Explore.ServiceDefaults.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Serilog;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;

namespace Explore.Blazor.IntegrationTests.Services;

public sealed class BffRefreshDiagnosticConfidentialityTests
{
    [Test]
    [Arguments("private")]
    [Arguments("invalid_grant")]
    [Arguments("transport")]
    [Arguments("options")]
    [Arguments("shape")]
    [Arguments("oversize")]
    [Arguments("chunked")]
    [Arguments("empty_token")]
    [Arguments("success")]
    public async Task ActualRefreshKeepsPrivateMaterialOutOfConfiguredSinkAndRejection(string failure)
    {
        string canary = Guid.CreateVersion7().ToString("N");
        string refreshToken = Guid.CreateVersion7().ToString("N");
        string replacementAccessToken = Guid.CreateVersion7().ToString("N");
        var collector = new Collector();
        using var harness = new LogHarness(collector);
        var logs = harness.Factory;
        var session = new RecordingSessionHandler();
        var monitor = Substitute.For<IOptionsMonitor<OpenIdConnectOptions>>();
        monitor.Get(canary).Returns(_ => failure == "options"
            ? throw new PrivateCredentialFailure(canary)
            : new OpenIdConnectOptions
            {
                ClientId = canary,
                ClientSecret = canary,
                ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(
                    new OpenIdConnectConfiguration { TokenEndpoint = $"https://provider.example.test/{canary}" })
            });
        using var transport = new RefreshTransport(failure, canary, replacementAccessToken);
        using var httpClient = new HttpClient(transport);
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(httpClient);
        var authentication = Substitute.For<IAuthenticationService>();
        authentication.SignOutAsync(Arg.Any<HttpContext>(), Arg.Any<string>(), Arg.Any<AuthenticationProperties>())
            .Returns(_ => Task.FromException(new PrivateCredentialFailure(canary)));
        using var services = new ServiceCollection().AddSingleton(authentication).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = "GET";
        http.Request.Path = "/auth/status";
        http.Request.Headers.Accept = "text/html";
        var properties = new AuthenticationProperties();
        properties.Items[EventBffAuthenticationConstants.OidcSchemePropertyKey] = canary;
        // An unreadable token takes the real refresh branch without clock-dependent expiry waits.
        properties.StoreTokens([
            new AuthenticationToken { Name = "access_token", Value = canary },
            new AuthenticationToken { Name = "refresh_token", Value = refreshToken }
        ]);
        var context = new CookieValidatePrincipalContext(http,
            new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler)),
            new CookieAuthenticationOptions(),
            new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", canary)], "cookie")),
                properties, CookieAuthenticationDefaults.AuthenticationScheme));
        var events = new EventBffTokenRefreshCookieEvents(monitor, clients, session,
            logs.CreateLogger<EventBffTokenRefreshCookieEvents>());
        using var scope = logs.CreateLogger<BffRefreshDiagnosticConfidentialityTests>()
            .BeginScope(new Dictionary<string, object> { ["PrivateScope"] = canary, ["Reason"] = canary });

        await events.ValidatePrincipal(context);

        await Assert.That(transport.CallCount).IsEqualTo(failure == "options" ? 0 : 1);
        if (failure == "success")
        {
            await Assert.That(context.ShouldRenew).IsTrue();
            await Assert.That(context.Properties.GetTokenValue("access_token")).IsEqualTo(replacementAccessToken);
            await Assert.That(context.Properties.GetTokenValue("refresh_token")).IsEqualTo(refreshToken);
            await Assert.That(session.RejectedReason).IsNull();
        }
        else
        {
            await Assert.That(context.Principal).IsNull();
            await Assert.That(http.Items[EventBffAuthenticationConstants.TokenRefreshRejectedItemKey]).IsEqualTo(true);
            string expected = failure switch
            {
                "invalid_grant" => "invalid_grant",
                "options" => "oidc_options_error",
                "transport" or "oversize" or "chunked" => "refresh_exception",
                "empty_token" => "missing_access_token",
                _ => "token_endpoint_rejected"
            };
            await Assert.That(session.RejectedReason).IsEqualTo(expected);
            await Assert.That(http.Response.Headers.Location.ToString()).Contains("reason=" + expected);
        }

        await Assert.That(collector.Events.Count > 0).IsTrue();
        foreach (LogEvent exported in collector.Events)
        {
            await Assert.That(exported.Exception).IsNull();
            string serialized = exported.RenderMessage(CultureInfo.InvariantCulture) + string.Join(' ', exported.Properties.Select(p => p.Key + p.Value));
            await Assert.That(serialized).DoesNotContain(canary);
            await Assert.That(serialized).DoesNotContain(refreshToken);
            await Assert.That(serialized).DoesNotContain(replacementAccessToken);
            await Assert.That(serialized).DoesNotContain(nameof(PrivateCredentialFailure));
            await Assert.That(exported.Properties.ContainsKey("PrivateScope")).IsFalse();
        }
    }

    [Test]
    [Arguments("Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectHandler")]
    [Arguments("Microsoft.IdentityModel.Tokens")]
    [Arguments("System.Net.Http.HttpClient.TokenRefresh")]
    [Arguments("Yarp.ReverseProxy.Forwarder")]
    [Arguments("Microsoft.Extensions.Hosting.Internal.Host")]
    public async Task SplitSinkExcludesFrameworkCopiesButRetainsNativeOutcome(string category)
    {
        string canary = Guid.CreateVersion7().ToString("N");
        var collector = new Collector();
        using var serilog = new LoggerConfiguration().Enrich.FromLogContext()
            .WithBffDiagnosticConfidentiality().WriteTo.Sink(collector).CreateLogger();
        serilog.ForContext("SourceContext", category).Error(new PrivateCredentialFailure(canary), "{PrivateValue}", canary);
        serilog.ForContext("SourceContext", typeof(EventBffTokenRefreshCookieEvents).FullName)
            .Warning("Refresh failed. FailureCategory={FailureCategory}", "refresh_exception");

        await Assert.That(collector.Events.Count).IsEqualTo(1);
        await Assert.That(collector.Events.Single().Exception).IsNull();
        await Assert.That(collector.Events.Single().RenderMessage(CultureInfo.InvariantCulture)).DoesNotContain(canary);
    }

    [Test]
    public async Task ScopeKeyNamedLikeATemplateToken_CannotReplaceTheNativeRefreshFailureCategory()
    {
        string canary = Guid.CreateVersion7().ToString("N");
        var collector = new Collector();
        using var harness = new LogHarness(collector);
        var logs = harness.Factory;
        var session = new RecordingSessionHandler();
        var monitor = Substitute.For<IOptionsMonitor<OpenIdConnectOptions>>();
        monitor.Get(Arg.Any<string>()).Returns(_ => throw new PrivateCredentialFailure(canary));
        using var transport = new RefreshTransport("options", canary, "unused");
        using var httpClient = new HttpClient(transport);
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(httpClient);
        var authentication = Substitute.For<IAuthenticationService>();
        using var services = new ServiceCollection().AddSingleton(authentication).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = "GET";
        http.Request.Path = "/auth/status";
        var properties = new AuthenticationProperties();
        properties.Items[EventBffAuthenticationConstants.OidcSchemePropertyKey] = "keycloak";
        properties.StoreTokens([
            new AuthenticationToken { Name = "access_token", Value = canary },
            new AuthenticationToken { Name = "refresh_token", Value = "refresh-token" }
        ]);
        var context = new CookieValidatePrincipalContext(http,
            new AuthenticationScheme(CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler)),
            new CookieAuthenticationOptions(),
            new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", canary)], "cookie")),
                properties, CookieAuthenticationDefaults.AuthenticationScheme));
        var events = new EventBffTokenRefreshCookieEvents(monitor, clients, session,
            logs.CreateLogger<EventBffTokenRefreshCookieEvents>());

        using var scope = logs.CreateLogger<BffRefreshDiagnosticConfidentialityTests>()
            .BeginScope(new Dictionary<string, object> { ["FailureCategory"] = canary });
        await events.ValidatePrincipal(context);

        await Assert.That(collector.Events.Count > 0).IsTrue();
        foreach (LogEvent exported in collector.Events)
        {
            string serialized = exported.RenderMessage(CultureInfo.InvariantCulture) + string.Join(' ', exported.Properties.Select(p => p.Key + p.Value));
            await Assert.That(serialized).DoesNotContain(canary);
        }
        await Assert.That(collector.Events.Any(e => e.RenderMessage(CultureInfo.InvariantCulture).Contains("reason=oidc_options_error", StringComparison.Ordinal))).IsTrue();
        LogEvent resolution = collector.Events.Single(e =>
            e.MessageTemplate.Text.Contains("Failed to resolve OIDC options", StringComparison.Ordinal));
        await Assert.That(((ScalarValue)resolution.Properties["FailureCategory"]).Value).IsEqualTo("oidc_options_error");
    }

    [Test]
    public async Task ScopeKeyNamedLikeATemplateToken_CannotReplaceTheNativeArgumentOnAGenericDiagnosticEvent()
    {
        string canary = Guid.CreateVersion7().ToString("N");
        var collector = new Collector();
        using var harness = new LogHarness(collector);
        var logger = harness.Factory.CreateLogger("Explore.Blazor.Diagnostics");

        using (logger.BeginScope(new Dictionary<string, object> { ["PrivateScope"] = canary, ["FailureCategory"] = canary }))
        {
            logger.LogWarning("Operation rejected. FailureCategory={FailureCategory}", "safe_category");
        }

        await Assert.That(collector.Events.Count).IsEqualTo(1);
        LogEvent exported = collector.Events.Single();
        string serialized = exported.RenderMessage(CultureInfo.InvariantCulture) + string.Join(' ', exported.Properties.Select(p => p.Key + p.Value));
        await Assert.That(serialized).DoesNotContain(canary);
        await Assert.That(exported.Properties.ContainsKey("PrivateScope")).IsFalse();
        await Assert.That(((ScalarValue)exported.Properties["FailureCategory"]).Value).IsEqualTo("safe_category");
    }

    [Test]
    public async Task RuntimeMetadataScope_KeepsTemplateFieldsAndDropsTheMetadataFromTheSink()
    {
        string[] runtimeMetadata = ["RequestId", "RequestPath", "ConnectionId", "MachineName", "ProcessId", "ThreadId"];
        var collector = new Collector();
        using var harness = new LogHarness(collector);
        var logger = harness.Factory.CreateLogger("Explore.Blazor.Diagnostics");

        // ASP.NET Core's hosting scope and the configured Serilog enrichers attach these to every request log.
        using (logger.BeginScope(runtimeMetadata.ToDictionary(name => name, name => (object)(name + "-value"))))
        {
            logger.LogWarning("Operation rejected. FailureCategory={FailureCategory}", "safe_category");
        }

        await Assert.That(collector.Events.Count).IsEqualTo(1);
        LogEvent exported = collector.Events.Single();
        await Assert.That(exported.Properties.ContainsKey("FailureCategory")).IsTrue();
        await Assert.That(exported.RenderMessage(CultureInfo.InvariantCulture)).Contains("safe_category");
        foreach (string name in runtimeMetadata)
            await Assert.That(exported.Properties.ContainsKey(name)).IsFalse();
    }

    [Test]
    public async Task LogContextPropertyNamedLikeATemplateToken_CannotReplaceTheNativeArgument()
    {
        string canary = Guid.CreateVersion7().ToString("N");
        var collector = new Collector();
        using var harness = new LogHarness(collector);
        var logger = harness.Factory.CreateLogger("Explore.Blazor.Diagnostics");

        using (LogContext.PushProperty("FailureCategory", canary))
        {
            logger.LogWarning("Operation rejected. FailureCategory={FailureCategory}", "safe_category");
        }

        await Assert.That(collector.Events.Count).IsEqualTo(1);
        LogEvent exported = collector.Events.Single();
        await Assert.That(((ScalarValue)exported.Properties["FailureCategory"]).Value).IsEqualTo("safe_category");
        await Assert.That(exported.RenderMessage(CultureInfo.InvariantCulture)).DoesNotContain(canary);
    }

    private sealed class LogHarness : IDisposable
    {
        private readonly Logger serilog;
        private readonly ILoggerFactory inner;

        public LogHarness(Collector collector)
        {
            serilog = new LoggerConfiguration().MinimumLevel.Debug()
                .Enrich.FromLogContext().WithBffDiagnosticConfidentiality()
                .WriteTo.Sink(collector).CreateLogger();
            inner = LoggerFactory.Create(builder => builder.AddSerilog(serilog, dispose: false));
            Factory = inner.IgnoreScopes();
        }

        public ILoggerFactory Factory { get; }

        public void Dispose()
        {
            inner.Dispose();
            serilog.Dispose();
        }
    }

    private sealed class RefreshTransport(string failure, string canary, string replacement) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            if (failure == "transport")
                throw new PrivateCredentialFailure(canary);
            string body = failure switch
            {
                "success" => JsonSerializer.Serialize(new { access_token = replacement }),
                "empty_token" => "{\"access_token\":null}",
                "shape" => "{\"error\":{\"private\":\"" + canary + "\"}}",
                "oversize" => new string('x', 64 * 1024 + 1),
                _ => JsonSerializer.Serialize(new { error = failure == "invalid_grant" ? failure : canary })
            };
            return Task.FromResult(new HttpResponseMessage(failure is "success" or "empty_token" ? HttpStatusCode.OK : HttpStatusCode.BadRequest)
            {
                Content = failure == "chunked"
                    ? new UnknownLengthContent(new byte[64 * 1024 + 1])
                    : new StringContent(body)
            });
        }
    }

    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(bytes).AsTask();
        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }

    private sealed class Collector : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class PrivateCredentialFailure(string canary) : HttpRequestException(canary);

    private sealed class RecordingSessionHandler : IEventBffCookieSessionHandler
    {
        public string? RejectedReason { get; private set; }

        public Task OnSigningInAsync(CookieSigningInContext context) => Task.CompletedTask;

        public Task<bool> ValidatePrincipalAsync(CookieValidatePrincipalContext context) => Task.FromResult(true);

        public Task OnTokenRefreshSucceededAsync(
            CookieValidatePrincipalContext context,
            IReadOnlyList<AuthenticationToken> refreshedTokens) => Task.CompletedTask;

        public Task OnTokenRefreshRejectedAsync(
            CookieValidatePrincipalContext context,
            EventBffSessionRejectionCategory category,
            string reason)
        {
            RejectedReason = reason;
            return Task.CompletedTask;
        }

        public Task<bool> TryRedirectRejectedHtmlNavigationAsync(
            CookieValidatePrincipalContext context,
            string reason) => Task.FromResult(false);
    }
}
