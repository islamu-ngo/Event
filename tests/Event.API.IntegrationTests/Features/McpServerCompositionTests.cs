using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Explore.API.Mcp;
using Explore.Application.Features.AiAssistant.Tools;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using TUnit.Core;

namespace ApiIntegrationTests.Features;

/// <summary>
/// Every API host composes the MCP server, and test suites build hundreds of hosts in one process. A host whose
/// composition is reachable from a process-wide static after disposal keeps its whole service graph in memory
/// (modelcontextprotocol/csharp-sdk#1898), which grows a suite run until the operating system kills it.
/// </summary>
public sealed class McpServerCompositionTests
{
    private const int Providers = 3;
    private static readonly Type[] ToolTypes = [typeof(AiToolRegistryMcpTools), typeof(AiAssistantMcpTools), typeof(EventManagementMcpTools)];
    private static readonly Type[] ResourceTypes = [typeof(AiAssistantMcpResources), typeof(EventManagementMcpResources)];
    private static readonly Type[] PromptTypes = [typeof(AiAssistantMcpPrompts)];

    [Test]
    public async Task AddExploreMcpServer_WhenItsProviderIsDisposed_LeavesNothingAlive()
    {
        var providers = new List<WeakReference>();
        for (int i = 0; i < Providers; i++)
            providers.Add(await ComposeMaterializeAndDisposeAsync());

        for (int i = 0; i < 3 && providers.Any(provider => provider.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        await Assert.That(providers.Count(provider => provider.IsAlive)).IsEqualTo(0);
    }

    [Test]
    public async Task AddExploreMcpServer_RegistersExactlyTheDeclaredSurfaces()
    {
        await using ServiceProvider provider = Compose();

        await Assert.That(provider.GetServices<McpServerTool>().Count()).IsEqualTo(Attributed<McpServerToolAttribute>(ToolTypes));
        await Assert.That(provider.GetServices<McpServerResource>().Count()).IsEqualTo(Attributed<McpServerResourceAttribute>(ResourceTypes));
        await Assert.That(provider.GetServices<McpServerPrompt>().Count()).IsEqualTo(Attributed<McpServerPromptAttribute>(PromptTypes));
        int projected = AiToolContractRegistry.CreateDefault().Definitions.Count(definition => definition.ExposeToMcp);
        await Assert.That(projected).IsGreaterThan(0);
        await Assert.That(provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!
            .OfType<AiMcpProjectedProposalTool>().Count()).IsEqualTo(projected);
    }

    /// <summary>
    /// The composition registers resources itself (temporary TMP-MCP-001) because the SDK's <c>WithResources&lt;T&gt;()</c>
    /// cannot take serializer options. They must describe and authorize exactly what the SDK's registration would.
    /// </summary>
    [Test]
    public async Task AddExploreMcpServer_RegistersResourcesAsTheSdkWould()
    {
        await using ServiceProvider composed = Compose();
        var sdk = new ServiceCollection();
        sdk.AddLogging();
        // This reference provider stays reachable after disposal, the defect the composition avoids; one small
        // provider per run is the price of comparing against the SDK's own registration.
        sdk.AddMcpServer()
            .WithResources<AiAssistantMcpResources>()
            .WithResources<EventManagementMcpResources>();
        await using ServiceProvider reference = sdk.BuildServiceProvider();

        string[] expected = Describe(reference);
        await Assert.That(expected.Length).IsGreaterThan(0);
        await Assert.That(Describe(composed)).IsEquivalentTo(expected);
    }

    private static ServiceProvider Compose()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // The host registers the AI tool registry elsewhere; the projected-tool setup reads it.
        services.AddSingleton<IAiToolContractRegistry>(AiToolContractRegistry.CreateDefault());
        services.AddExploreMcpServer(stateless: true);
        return services.BuildServiceProvider();
    }

    // Not inlined, so no local of the test method can hold the provider while it is collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ComposeMaterializeAndDisposeAsync()
    {
        ServiceProvider provider = Compose();

        // Resolving the primitives is what MapMcp does at startup; registration alone creates nothing.
        await Assert.That(provider.GetServices<McpServerTool>().Count()).IsGreaterThan(0);
        await Assert.That(provider.GetServices<McpServerResource>().Count()).IsGreaterThan(0);
        await Assert.That(provider.GetServices<McpServerPrompt>().Count()).IsGreaterThan(0);

        await provider.DisposeAsync();
        return new WeakReference(provider);
    }

    private static int Attributed<TAttribute>(Type[] types) where TAttribute : Attribute =>
        types.Sum(type => type
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
            .Count(method => method.GetCustomAttribute<TAttribute>() is not null));

    private static string[] Describe(IServiceProvider provider) =>
        provider.GetServices<McpServerResource>()
            .Select(resource => string.Join(" | ",
                JsonSerializer.Serialize(resource.ProtocolResourceTemplate, McpJsonUtilities.DefaultOptions),
                resource.IsTemplated,
                string.Join(", ", resource.Metadata.Select(item => item is AuthorizeAttribute authorize
                    ? $"Authorize({authorize.Policy})"
                    : item.GetType().FullName))))
            .Order(StringComparer.Ordinal)
            .ToArray();
}
