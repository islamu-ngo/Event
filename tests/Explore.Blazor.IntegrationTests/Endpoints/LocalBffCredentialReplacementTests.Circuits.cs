using System.Buffers;
using System.Net.WebSockets;
using System.Security.Claims;
using Explore.Blazor.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Explore.Blazor.IntegrationTests.Endpoints;

public sealed partial class LocalBffCredentialReplacementTests
{
    private sealed class StartupHttpContextGap(
        IHttpContextAccessor accessor, AuthenticationStateProvider authentication, bool suppressContext) : CircuitHandler
    {
        private HttpContext? _saved;
        private int _observeNextActivity;
        private readonly TaskCompletionSource _incompleteActivity = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task IncompleteActivityObserved => _incompleteActivity.Task;
        internal void ArmIncompleteActivityObservation() => Interlocked.Exchange(ref _observeNextActivity, 1);
        internal bool ObservedAuthenticatedLocalState { get; private set; }
        internal bool SuppressedHttpContext { get; private set; }
        public override int Order => int.MinValue;
        public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
        {
            if (!suppressContext) return;
            ClaimsPrincipal principal = (await authentication.GetAuthenticationStateAsync()).User;
            ObservedAuthenticatedLocalState = principal.Identity?.IsAuthenticated == true && principal.HasClaim("auth_provider", "local");
            _saved = accessor.HttpContext;
            SuppressedHttpContext = _saved is not null;
            accessor.HttpContext = null;
        }
        internal void Restore()
        {
            if (suppressContext) accessor.HttpContext = _saved;
        }
        public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
            => async activity =>
            {
                Task pending = next(activity);
                if (Interlocked.Exchange(ref _observeNextActivity, 0) == 1 && !pending.IsCompleted)
                    _incompleteActivity.TrySetResult();
                await pending;
            };
    }

    private sealed class CircuitProbe(
        AuthenticationStateProvider authentication,
        ICircuitAccessTokenService tokens,
        ICircuitUserContext user,
        IBffAuthCookieStore cookies,
        TaskCompletionSource<CircuitProbe> opened,
        StartupHttpContextGap? startupGap,
        IServiceProvider scopedServices) : CircuitHandler, IDisposable
    {
        private int _dispatches;
        internal AuthenticationStateProvider Authentication => authentication;
        internal ICircuitAccessTokenService Tokens => tokens;
        internal ICircuitUserContext User => user;
        internal IBffAuthCookieStore Cookies => cookies;
        internal StartupHttpContextGap? StartupGap => startupGap;
        internal TokenCircuitHandler TokenHandler { get; private set; } = null!;
        internal int Dispatches => Volatile.Read(ref _dispatches);
        internal TaskCompletionSource Anonymous { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override int Order => int.MaxValue;

        public override Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
        {
            startupGap?.Restore();
            TokenHandler = scopedServices.GetServices<CircuitHandler>().OfType<TokenCircuitHandler>().Single();
            authentication.AuthenticationStateChanged += OnAuthenticationChanged;
            opened.TrySetResult(this);
            return Task.CompletedTask;
        }

        private async void OnAuthenticationChanged(Task<AuthenticationState> state)
        {
            if ((await state).User.Identity?.IsAuthenticated != true) Anonymous.TrySetResult();
        }

        public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> next)
            => async activity =>
            {
                Interlocked.Increment(ref _dispatches);
                await next(activity);
            };

        public void Dispose() => authentication.AuthenticationStateChanged -= OnAuthenticationChanged;
    }

    private sealed class LiveCircuit(WebSocket socket, IHubProtocol protocol, CircuitProbe probe) : IAsyncDisposable
    {
        internal CircuitProbe Probe => probe;
        internal async Task NavigateAsync(string fragment)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await InvokeAsync(socket: socket, protocol: protocol, method: "OnLocationChanged",
                arguments: [$"https://localhost/#{fragment}", string.Empty, false], cancellationToken: timeout.Token);
        }

        internal static async Task InvokeAsync(WebSocket socket, IHubProtocol protocol, string method, object?[] arguments,
            CancellationToken cancellationToken)
        {
            string invocationId = Guid.CreateVersion7().ToString("N");
            var writer = new ArrayBufferWriter<byte>();
            protocol.WriteMessage(new InvocationMessage(invocationId, method, arguments), writer);
            await socket.SendAsync(writer.WrittenMemory, WebSocketMessageType.Binary, true, cancellationToken);
            CompletionMessage? completion = null;
            while (completion is null)
            {
                byte[] bytes = await ReceiveAsync(socket, cancellationToken);
                var sequence = new ReadOnlySequence<byte>(bytes);
                while (protocol.TryParseMessage(ref sequence, CircuitInvocationBinder.Instance, out HubMessage? message))
                    if (message is CompletionMessage candidate && candidate.InvocationId == invocationId) completion = candidate;
            }
            await Assert.That(completion.Error).IsNull().Because("The real Blazor hub invocation must complete without a harness error.");
        }

        internal static async Task<byte[]> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
        {
            var writer = new ArrayBufferWriter<byte>();
            var buffer = new byte[4096];
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close) throw new InvalidOperationException("The native circuit closed before completing its activity.");
                writer.Write(buffer.AsSpan(0, result.Count));
            } while (!result.EndOfMessage);
            return writer.WrittenSpan.ToArray();
        }

        public ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CircuitInvocationBinder : IInvocationBinder
    {
        internal static CircuitInvocationBinder Instance { get; } = new();
        public IReadOnlyList<Type> GetParameterTypes(string methodName) => [];
        public Type GetReturnType(string invocationId) => typeof(string);
        public Type GetStreamItemType(string streamId) => typeof(object);
    }
}
