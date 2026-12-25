using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Llm;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.RoslynFeatures;
using RoslynSentinel.Server.Advanced.Llm;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Experimental;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Shared service registration helpers used by both the stdio server (Program.cs)
/// and the separate HTTP host (RoslynSentinel.HttpHost).
/// </summary>
public static class RoslynSentinelServiceExtensionsAdvanced
{
    /// <summary>
    /// Registers the LM Studio-backed <see cref="ILlmClient"/>. Kept in the Server project because
    /// <c>AddHttpClient</c> needs Microsoft.Extensions.Http, which no lower layer references. Hosts call it
    /// after <c>AddRoslynSentinelEnginesAdvanced</c>; a test that needs <see cref="ILlmClient"/> registers a fake instead.
    /// </summary>
    public static IServiceCollection AddRoslynSentinelLlmClient(this IServiceCollection services)
    {
        // LmStudioClient talks to a locally-hosted LM Studio server (OpenAI-compatible
        // /v1/chat/completions). AddHttpClient<LmStudioClient> registers the concrete type keyed
        // to its own HttpClient; the extra AddSingleton<ILlmClient> below forwards to that same
        // instance so CommentingEngine (which depends on the interface) resolves it.
        services.AddHttpClient<LmStudioClient>(client =>
        {
            client.BaseAddress = new Uri(LlmOptions.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(LlmOptions.TimeoutSeconds);
        });
        services.AddSingleton<ILlmClient>(sp => sp.GetRequiredService<LmStudioClient>());

        return services;
    }

    /// <summary>Registers the Basic and Advanced tools for a resolved tool surface.</summary>
    public static IMcpServerBuilder AddRoslynSentinelToolsAdvanced(this IMcpServerBuilder mcpBuilder,
        IServiceCollection services, ToolsetResolveResult surface)
    {
        // Registers the Basic tools and both request filters (including the drift-check filter).
        mcpBuilder.AddRoslynSentinelToolsBasic(services, surface);

        // Unconditional, mode-independent dependencies of the Advanced tool classes.
        services.AddRoslynSentinelToolServicesAdvanced();
        services.AddRoslynSentinelRoslynFeatures();

        // Every [McpServerToolType] class of the Advanced, Experimental and SubAgent assemblies is registered; the filter carries
        // today's served names (see the Basic registration).
        var allAdvancedTypes = DeclaredToolCatalog.Instance.AdvancedTypes;
        var filterBuilder = ToolSurfaceFilterBuilder.GetOrAdd(services);
        filterBuilder.AllowedNames = surface.EnabledToolNames;
        filterBuilder.AddSurface(allAdvancedTypes, allAdvancedTypes, null, surface.LockedToolNames);
        RoslynSentinelServiceExtensionsBasic.AddStartupToolClasses(services, allAdvancedTypes);

        return mcpBuilder;
    }
}
