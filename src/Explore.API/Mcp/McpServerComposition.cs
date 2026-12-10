using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Explore.API.Mcp;

/// <summary>Registers the API's MCP server: its HTTP transport, authorization filters, and tool, resource and prompt types.</summary>
internal static class McpServerComposition
{
    internal static IServiceCollection AddExploreMcpServer(this IServiceCollection services, bool stateless)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Each composition owns its serializer options. Without them the SDK creates every tool, prompt and resource
        // under the process-wide McpJsonUtilities.DefaultOptions, and Microsoft.Extensions.AI caches each method's
        // descriptor against those options with a binding delegate that captures this service provider. The cache
        // never drops the entry, so every disposed host stays in memory (modelcontextprotocol/csharp-sdk#1898).
        // Owned options make the cache entry die with the host; serialization is unchanged because the copy carries
        // the same resolver and settings.
        var serializerOptions = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);

        services.AddMcpServer()
            .WithHttpTransport(options => options.Stateless = stateless)
            .AddAuthorizationFilters()
            .WithTools<AiToolRegistryMcpTools>(serializerOptions)
            .WithTools<AiAssistantMcpTools>(serializerOptions)
            .WithTools<EventManagementMcpTools>(serializerOptions)
            .WithOwnedResources<AiAssistantMcpResources>(serializerOptions)
            .WithOwnedResources<EventManagementMcpResources>(serializerOptions)
            .WithPrompts<AiAssistantMcpPrompts>(serializerOptions);
        // Scoped because the disclosure gateway it wraps resolves per-request tenant disclosure policy.
        services.AddScoped<EventMcpLocationDisclosureGuard>();
        services.AddSingleton<IConfigureOptions<McpServerOptions>, AiMcpProjectedToolOptionsSetup>();
        return services;
    }

    /// <summary>
    /// The SDK's <c>WithResources&lt;T&gt;()</c>, which has no serializer-options overload, with the composition's
    /// options added: the same method discovery, one singleton per <see cref="McpServerResourceAttribute"/> method,
    /// and a target created per read from the request's services. Temporary <c>TMP-MCP-001</c>.
    /// </summary>
    private static IMcpServerBuilder WithOwnedResources<[DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicMethods |
        DynamicallyAccessedMemberTypes.NonPublicMethods |
        DynamicallyAccessedMemberTypes.PublicConstructors)] TResource>(
        this IMcpServerBuilder builder, JsonSerializerOptions serializerOptions)
        where TResource : class
    {
        const BindingFlags Methods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        foreach (MethodInfo method in typeof(TResource).GetMethods(Methods))
        {
            if (method.GetCustomAttribute<McpServerResourceAttribute>() is null)
                continue;

            builder.Services.AddSingleton(services =>
            {
                var options = new McpServerResourceCreateOptions { Services = services, SerializerOptions = serializerOptions };
                return method.IsStatic
                    ? McpServerResource.Create(method, options: options)
                    : McpServerResource.Create(method, static request => CreateTarget(request.Services), options);
            });
        }

        return builder;

        static object CreateTarget(IServiceProvider? services) =>
            services is not null
                ? ActivatorUtilities.CreateInstance<TResource>(services)
                : Activator.CreateInstance<TResource>();
    }
}
