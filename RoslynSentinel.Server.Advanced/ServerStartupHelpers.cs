// ServerStartupHelpers.cs v1
using System.Diagnostics;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Core.Workspace;

using RoslynSentinel.Server.Advanced.ToolSurface;
using Serilog;
using Serilog.Extensions.Logging;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Shared startup utilities used by all four server entry points
/// (Basic/Advanced × stdio/HTTP). Centralises argument parsing, Serilog
/// configuration, crash handlers, DI logger registration, and
/// ValidateOnBuild so each Program file is a minimal shell.
/// </summary>
public static class ServerStartupHelpers
{
    // ── Toolset aliases ──────────────────────────────────────────────────────

    private static readonly Dictionary<string, string> ToolsetAliases =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Toolset1: Async-migration / ongoing refactoring work.
            //   Includes: Workspace + Quality + Intelligence + Refactor (+ Augment).
            //   Excludes: Generation (scaffolding tools).
            ["Toolset1"] = "Workspace,Quality,Intelligence,Refactor",
        };

    /// <summary>The toolset name of the surface used when resolution failed: only the always-available tools, nothing locked.</summary>
    public const string HaltedSurfaceName = "halted";

    /// <summary>The surface served when the tool surface failed to resolve: only <see cref="ToolSurfaceNames.AlwaysAvailable"/>.</summary>
    public static ToolsetResolveResult HaltedSurface() => new(
        HaltedSurfaceName, ToolSurfaceSource.ModeAlias,
        new HashSet<string>(ToolSurfaceNames.AlwaysAvailable, StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal));

    // ── Argument parsing ─────────────────────────────────────────────────────

    /// <summary>
    /// Parses the standard RoslynSentinel command-line arguments.
    /// </summary>
    /// <param name="args">Raw command-line args.</param>
    /// <param name="allModes">Full mode set for this variant (Basic vs Advanced).</param>
    /// <param name="modeArg">The raw --mode value (or "all").</param>
    /// <param name="activeModes">Resolved, expanded set of active modes.</param>
    /// <param name="solutionPath">Value of --solution=, or null. May be absolute or relative;
    /// relative paths are resolved via <see cref="PersistentWorkspaceManager"/>
    /// against the current directory, --base-repo-dir (if set), or the server's install directory.</param>
    /// <param name="baseRepoDirectory">Value of --base-repo-dir=, or null. Used to resolve relative --solution/LoadSolutionTool paths.</param>
    /// <param name="includeTools">Parsed --include-tools value: individual tool-class names to
    /// activate in addition to whatever --mode resolves, e.g. "GitTools,ScanTools".</param>
    /// <param name="excludeTools">Parsed --exclude-tools value: individual tool-class names to
    /// deactivate even if --mode or --include-tools would otherwise activate them. Always wins.</param>
    /// <param name="operatingMode"><see cref="OperatingMode.Testing"/> when --testing is present,
    /// otherwise <see cref="OperatingMode.Production"/>. Note this is deliberately a separate switch
    /// from --mode, which means tool activation.</param>
    public static void ParseArgs(
        string[] args,
        HashSet<string> allModes,
        out string modeArg,
        out HashSet<string> activeModes,
        out string? solutionPath,
        out string? baseRepoDirectory,
        out HashSet<string> includeTools,
        out HashSet<string> excludeTools,
        out OperatingMode operatingMode)
    {
        var parsedArgs = StartupArgs.Parse(args);
        var env = StartupSettings.EnvironmentReader;
        operatingMode = ServerHostSettings.TestingSetting.Read(parsedArgs, env).Value ? OperatingMode.Testing : OperatingMode.Production;

        // No --mode/--modes means no mode set is loaded (activeModes ends up empty) -> a caller
        // must opt in via --mode=all, an explicit mode list, or --include-tools.
        modeArg = ServerHostSettings.ModeSetting.Read(parsedArgs, env).Value ?? ServerHostSettings.ModesSetting.Read(parsedArgs, env).Value ?? "";
        solutionPath = ServerHostSettings.SolutionSetting.Read(parsedArgs, env).Value;
        baseRepoDirectory = ServerHostSettings.BaseRepoDirSetting.Read(parsedArgs, env).Value;

        var resolvedModeArg = ToolsetAliases.TryGetValue(modeArg, out var alias) ? alias : modeArg;

        var requestedModes = resolvedModeArg.Split(',')
            .Select(m => m.Trim())
            .Where(m => m.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // "all" expands to the full allModes set; when combined with other entries (e.g.
        // "all,admin") those extras are unioned in rather than being treated as literal mode
        // names alongside a no-op "all" -> otherwise "all" could only ever be used alone.
        // Exclusive modes (claude-lean) restrict the tool surface rather than add to it, and opt-in
        // modes (OptInModes, e.g. the EditSnippets experiment) are experiment-only; so "all" must
        // pick up neither; they apply only when named explicitly.
        activeModes = requestedModes.Contains("all")
            ? ExpandAllModes(allModes)
            : requestedModes;
        if (requestedModes.Contains("all"))
        {
            foreach (var extra in requestedModes.Where(m => !m.Equals("all", StringComparison.OrdinalIgnoreCase)))
            {
                activeModes.Add(extra);
            }
        }

        includeTools = NormalizeToolClassNames(ParseNameList(ServerHostSettings.IncludeToolsSetting.Read(parsedArgs, env).Value));
        excludeTools = NormalizeToolClassNames(ParseNameList(ServerHostSettings.ExcludeToolsSetting.Read(parsedArgs, env).Value));
    }

    private static HashSet<string> ParseNameList(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : value.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the comma-separated <c>--hide-tools</c> list: individual tool names (MCP tool names, not
    /// class names) to drop from the exclusive claude-lean allow-list. Needed because a tool such as
    /// WriteFile shares its class with another core tool, so <c>--exclude-tools</c> (per class) cannot
    /// hide it alone. Applies only in claude-lean (the only mode with an allow-list); unknown names are
    /// ignored, so a name may be passed before it is a core tool.
    /// </summary>
    public static HashSet<string> ParseHideTools(string[] args) => ParseNameList(ReadHostSetting(ServerHostSettings.HideToolsSetting, args));

    /// <summary>
    /// Reads the comma-separated <c>--additional-tools</c> list as tool, class or toolset names, in the order given and without
    /// duplicates. Validation is <see cref="ToolsetResolver.ResolveNames"/>'s, done by <see cref="ApplyStartupToolsets"/>.
    /// </summary>
    public static IReadOnlyList<string> ParseToolsetNames(string[] args) =>
        ParseNameList(ReadHostSetting(ServerHostSettings.AdditionalToolsSetting, args)).ToList();

    /// <summary>
    /// Switches on the <c>--additional-tools</c> names (tool, class or toolset names) at startup. Call it after the host is built and
    /// BEFORE the host starts, so the first tools/list already contains the tools. Returns one warning per problem (empty = clean).
    /// When a <see cref="TabToolsetStateStore"/> is registered, the tool names saved by an earlier run replace the
    /// <c>--additional-tools</c> names (names the registry does not have are dropped, with one warning for the whole restore), and every
    /// later runtime change is written back to the tab's state file through <see cref="ToolsetService.RuntimeNamesChanged"/>.
    /// An unknown <c>--additional-tools</c> name is reported as a configuration problem with candidates and nothing from that list is applied.
    /// Never throws: a bad toolset list must not stop the server, which can still run with a smaller surface.
    /// </summary>
    public static IReadOnlyList<string> ApplyStartupToolsets(IServiceProvider services, string[] args)
    {
        var requested = ParseToolsetNames(args);
        var enable = requested.ToList();
        var disable = new List<string>();
        IReadOnlyDictionary<string, string>? restoredToolSets = null;
        var warnings = new List<string>();
        var toolsetService = services.GetService<ToolsetService>();
        var store = services.GetService<TabToolsetStateStore>();

        if (store is not null)
        {
            store.ConfiguredEnabledTools = requested;
            try
            {
                var saved = store.Load();
                if (saved is not null)
                {
                    var registry = services.GetService<ToolRegistry>();
                    var dropped = new List<string>();
                    enable = KeepRegisteredNames(saved.EnabledToolSets, registry, dropped);
                    disable = KeepRegisteredNames(saved.DisabledTools ?? Array.Empty<string>(), registry, dropped);
                    restoredToolSets = saved.ToolSetByTool;
                    store.RestoredAtStartup = true;
                    var restored = $"toolsets restored from tab state: enabled {string.Join(",", enable)}; disabled {string.Join(",", disable)}";
                    warnings.Add(dropped.Count == 0
                        ? restored
                        : $"{restored}; dropped (no registered tool has the name): {string.Join(",", dropped)}");
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"tab toolset state not read: {ex.Message}");
            }
        }

        // Surface resolution (ToolSurfaceSettings.ResolveSurface) ignores the legacy mode flags when a toolset flag is given; say so.
        static bool HasFlag(string[] tokens, string flag) =>
            tokens.Any(t => t == flag || t.StartsWith(flag + "=", StringComparison.Ordinal));

        if (HasFlag(args, "--toolset") || HasFlag(args, "--toolset-file") || HasFlag(args, "--tools"))
        {
            foreach (var legacy in new[] { "--mode", "--modes", "--include-tools", "--exclude-tools", "--hide-tools" })
            {
                if (HasFlag(args, legacy))
                {
                    warnings.Add($"{legacy} is ignored: a toolset flag (--toolset, --toolset-file or --tools) is present.");
                }
            }
        }

        if (enable.Count == 0 && disable.Count == 0 && store is null)
        {
            return warnings;
        }

        if (toolsetService is null)
        {
            if (enable.Count > 0 || disable.Count > 0)
            {
                warnings.Add($"{ToolSurfaceNames.AdditionalToolsFlag}={string.Join(",", enable)} ignored: this server has no toolset service.");
            }

            return warnings;
        }

        // The saved toolset attribution (null for a state file from an older server) keeps ExposedBy "toolset:<name>" across a restart.
        ApplyStartupNames(toolsetService, enable, enabled: true, warnings, restoredToolSets);
        ApplyStartupNames(toolsetService, disable, enabled: false, warnings);

        // Subscribed after the apply on purpose: applying the startup names must not itself rewrite the file.
        if (store is not null)
        {
            toolsetService.RuntimeNamesChanged += (enabledTools, disabledTools) =>
                store.Save(enabledTools, disabledTools, toolsetService.GetRuntimeToolSets());
        }

        return warnings;
    }

    private static List<string> KeepRegisteredNames(IEnumerable<string> names, ToolRegistry? registry, List<string> dropped)
    {
        var kept = new List<string>();
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            if (registry is null || registry.Find(name) is not null)
            {
                kept.Add(name);
            }
            else
            {
                dropped.Add(name);
            }
        }

        return kept;
    }

    private static void ApplyStartupNames(ToolsetService toolsetService, List<string> names, bool enabled, List<string> warnings,
        IReadOnlyDictionary<string, string>? restoredToolSets = null)
    {
        if (names.Count == 0)
        {
            return;
        }

        try
        {
            var change = toolsetService.SetEnabled(names, enabled, restoredToolSets);
            if (change.Refused.Count > 0)
            {
                warnings.Add($"{ToolSurfaceNames.AdditionalToolsFlag}: not applied (locked or always on): {string.Join(", ", change.Refused)}.");
            }
        }
        catch (ToolsetValidationException ex)
        {
            // Same shape as a startup-configuration problem (Step 10): the flag, the unknown name and its candidates.
            var setting = ServerHostSettings.AdditionalToolsSetting;
            warnings.Add(StartupSettings.DescribeProblems(ex.Problems
                .Select(p => new ConfigurationProblem(ConfigurationProblemKind.PostConfigure, setting.Name, setting.Flag, null, p.Name, null, p.Candidates))
                .ToList()));
        }
        catch (InvalidOperationException ex)
        {
            warnings.Add($"{ToolSurfaceNames.AdditionalToolsFlag}={string.Join(",", names)} not applied: {ex.Message}");
        }
    }

    /// <summary>
    /// Every tool-class name the registry knows about (the single mode map), used to resolve a
    /// user-typed --include-tools/--exclude-tools name to the exact registered spelling.
    /// </summary>
    private static readonly HashSet<string> KnownToolClassNames =
        new(
            ToolClassRegistry.ModeToToolClasses.Values
                .SelectMany(classes => classes),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves each --include-tools/--exclude-tools name to the class name actually registered,
    /// accepting it with or without a legacy "Sentinel" prefix. Most classes are registered
    /// unprefixed (WorkspaceTools, GitTools) but a few keep the prefix (SymbolNavigationTools), and
    /// older launch scripts type the shortened form ("SymbolNavigationTools"). This previously prepended
    /// "Sentinel" to every name unconditionally, so "--exclude-tools=GitTools" became
    /// "SentinelGitTools" and silently matched nothing - which would have made the SubAgent
    /// recursion guard (--exclude-tools=SubAgentTools,SubAgentEvalTools) a no-op. A name matching
    /// no registered class is returned unchanged rather than guessed at.
    /// </summary>
    private static HashSet<string> NormalizeToolClassNames(HashSet<string> names)
    {
        const string prefix = "Sentinel";
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in names)
        {
            if (KnownToolClassNames.Contains(name))
            {
                result.Add(name);
            }
            else if (KnownToolClassNames.Contains(prefix + name))
            {
                result.Add(prefix + name);
            }
            else if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && KnownToolClassNames.Contains(name[prefix.Length..]))
            {
                result.Add(name[prefix.Length..]);
            }
            else
            {
                result.Add(name);
            }
        }

        return result;
    }

    /// <summary>
    /// Expands <paramref name="activeModes"/> into individual tool-class names via
    /// <paramref name="modeToToolClasses"/>, unions in <paramref name="includeTools"/>, then
    /// removes anything in <paramref name="excludeTools"/> (exclude always wins, applied last).
    /// </summary>
    public static HashSet<string> ResolveActiveToolClasses(
        HashSet<string> activeModes,
        IReadOnlyDictionary<string, string[]> modeToToolClasses,
        HashSet<string> includeTools,
        HashSet<string> excludeTools)
    {
        var activeToolClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var mode in activeModes)
        {
            // An unknown mode name contributes no classes here; HandleNoActiveTools reports it once at startup (DescribeUnknownModes).
            if (modeToToolClasses.TryGetValue(mode, out var classes))
            {
                foreach (var className in classes)
                {
                    activeToolClasses.Add(className);
                }
            }
        }

        foreach (var className in includeTools)
        {
            activeToolClasses.Add(className);
        }

        foreach (var className in excludeTools)
        {
            activeToolClasses.Remove(className);
        }

        return activeToolClasses;
    }

    /// <summary>
    /// Expands "all" to the modes it activates: every entry of <paramref name="allModes"/> except the
    /// exclusive and opt-in modes, which apply only when named explicitly.
    /// </summary>
    internal static HashSet<string> ExpandAllModes(HashSet<string> allModes) =>
        new(allModes.Where(m => !ToolClassRegistry.ExclusiveModes.Contains(m) && !ToolClassRegistry.OptInModes.Contains(m)),
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The tool-class names that --mode=all activates, computed the same way ParseArgs does it
    /// (no include or exclude lists).
    /// </summary>
    internal static IReadOnlySet<string> AllModeClasses()
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        return ResolveActiveToolClasses(
            ExpandAllModes(allModes),
            ToolClassRegistry.ModeToToolClasses,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Reads one host setting's effective value from <paramref name="args"/> without touching registry state.</summary>
    private static T ReadHostSetting<T>(StartupSetting<T> setting, string[] args) =>
        setting.Read(StartupArgs.Parse(args), StartupSettings.EnvironmentReader).Value;

    /// <summary>Parses --port (either "--port=N" or "--port N"); returns <paramref name="defaultPort"/> if absent or unparseable.</summary>
    public static int ParsePort(string[] args, int defaultPort = 5100)
    {
        // Absent, blank or unparseable (Source Default or Invalid) leaves the setting null, so the caller default applies.
        return ReadHostSetting(ServerHostSettings.PortSetting, args) ?? defaultPort;
    }

    /// <summary>Parses --transport (either "--transport=stdio|http" or "--transport stdio|http"); returns "stdio" if absent.</summary>
    public static string ParseTransport(string[] args) => ReadHostSetting(ServerHostSettings.TransportSetting, args) ?? ServerHostSettings.DefaultTransport;

    /// <summary>
    /// Parses --bind (<c>loopback</c> | <c>any</c>, case-insensitive). Default and unknown value: Loopback. Same
    /// convention as <see cref="ParseTransport"/> (no throw, no logging - Serilog is not configured yet at
    /// parse time); an unknown value falls to the safe, narrower default.
    /// </summary>
    public static HttpBindScope ParseBind(string[] args) =>
        ReadHostSetting(ServerHostSettings.BindSetting, args);

    /// <summary>
    /// Parses --respawn (<c>auto</c> | <c>none</c>, case-insensitive). When absent or unknown the default follows
    /// <paramref name="transport"/> (the value <see cref="ParseTransport"/> returned): http -> None, anything else
    /// (stdio) -> Auto.
    /// </summary>
    public static RespawnPolicy ParseRespawn(string[] args, string transport)
    {
        // Absent, blank or unknown (Source Default or Invalid) leaves the setting null, so the transport default applies.
        return ReadHostSetting(ServerHostSettings.RespawnSetting, args)
            ?? (string.Equals(transport, "http", StringComparison.OrdinalIgnoreCase)
                ? RespawnPolicy.None
                : RespawnPolicy.Auto);
    }

    /// <summary>
    /// Configures Kestrel's single listener for the HTTP hosts. <see cref="HttpBindScope.Loopback"/> (the default)
    /// listens on 127.0.0.1 only: the host has no authentication, so reaching it from another machine must be an
    /// explicit <c>--bind=any</c> choice (the launch scripts' <c>-Bind any</c>). <paramref name="port"/> 0 lets the OS
    /// pick; read the result back with <see cref="StartHttpHostAndAnnounceAsync"/>.
    /// </summary>
    public static void ConfigureHttpListener(
        Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions options, HttpBindScope bind, int port)
    {
        if (bind == HttpBindScope.Any)
        {
            options.ListenAnyIP(port);
        }
        else
        {
            options.Listen(System.Net.IPAddress.Loopback, port);
        }
    }

    /// <summary>
    /// Starts the already-mapped HTTP host (<c>StartAsync</c>, the first half of <c>RunAsync</c>), reads the
    /// address Kestrel actually bound (this is what makes <c>--port=0</c> usable), prints
    /// <c>listening: http://127.0.0.1:&lt;port&gt;/mcp</c> on stdout and to the log, and returns that URL. The caller then
    /// awaits <c>WaitForShutdownAsync</c> so shutdown behaves as it did under <c>RunAsync</c>. Serilog also writes to
    /// the console in HTTP mode, so the line is not the first one on stdout: a consumer scans for the
    /// <c>listening: </c> prefix. A wildcard bound host (<c>[::]</c>/<c>0.0.0.0</c>, from <c>--bind=any</c>) is printed as
    /// 127.0.0.1, which is reachable from this machine.
    /// </summary>
    public static async Task<string> StartHttpHostAndAnnounceAsync(
        Microsoft.AspNetCore.Builder.WebApplication app, Microsoft.Extensions.Logging.ILogger logger)
    {
        await app.StartAsync().ConfigureAwait(false);

        var server = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>();
        var bound = server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()
            ?.Addresses.FirstInOrderOrDefault();
        if (bound is null || !Uri.TryCreate(bound.Replace("[::]", "localhost").Replace("0.0.0.0", "localhost"), UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException(
                $"HTTP host started but reported no usable bound address (got '{bound ?? "(none)"}'); cannot print the listening URL.");
        }

        var host = uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "127.0.0.1" : uri.Host;
        var url = $"{uri.Scheme}://{host}:{uri.Port}/mcp";
        Console.WriteLine($"listening: {url}");
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("listening: {Url} | PID={Pid}", url, Environment.ProcessId);
        }

        return url;
    }

    // ── Fast-exit: --list-tools ───────────────────────────────────────────────

    /// <summary>
    /// If --list-tools is present, writes the tool list and returns true.
    /// The caller should return immediately when this returns true.
    /// </summary>
    /// <param name="args">Raw command-line args.</param>
    /// <param name="surface">The resolved tool surface, passed to <paramref name="registerTools"/>.</param>
    /// <param name="registerTools">The exact tool registration this entry point would perform
    /// against a real host -> e.g. <c>(b, s, surface) => b.AddRoslynSentinelToolsAdvanced(s, surface)</c>. Invoked against a
    /// throwaway <see cref="IServiceCollection"/>
    /// so the printed manifest is built the same way a live server's actually is, instead of a
    /// separate reflection pass that can drift from it (see
    /// docs/current/blockers/blocking_error_list_tools_misreports_tool_surface.md).</param>
    public static bool HandleListTools(
        string[] args,
        ToolsetResolveResult surface,
        Func<IMcpServerBuilder, IServiceCollection, ToolsetResolveResult, IMcpServerBuilder> registerTools)
    {
        if (!ReadHostSetting(ServerHostSettings.ListToolsSetting, args))
        {
            return false;
        }

        var outputPath = ReadHostSetting(ServerHostSettings.OutputSetting, args);
        var full = ReadHostSetting(ServerHostSettings.FullSetting, args);
        ConsoleMode.ListTools((mcpBuilder, services) => registerTools(mcpBuilder, services, surface), outputPath, full);
        return true;
    }

    // ── No-tools guard ────────────────────────────────────────────────────────

    /// <summary>
    /// Returns an operator-facing explanation when the resolved arguments would activate no tool
    /// classes at all, or null when at least one would be active. Call after
    /// <see cref="HandleListTools"/> and before building the host.
    /// </summary>
    /// <remarks>
    /// A server with no tools cannot do anything, but the failure used to surface from deep inside
    /// DI: launching with no <c>--mode</c> registered zero tool classes, then the DEBUG smoke
    /// check demanded <c>WorkspaceTools</c> unconditionally and threw
    /// "Tool type not resolvable: WorkspaceTools". That names a type the operator never
    /// mentioned and says nothing about the missing flag. Checked here instead, where the actual
    /// cause -> no <c>--mode</c> and no <c>--include-tools</c> -> is still known.
    ///
    /// Deliberately not defaulting to <c>--mode=all</c>: which tools are exposed changes agent
    /// behaviour measurably (see docs/current/project_wholefilewrite_gating_overnight_result_2026_09_08.md,
    /// where gating whole-file writes off scored 26/26 against a 47% baseline), so silently
    /// picking a tool surface for the caller would be the wrong kind of helpful. Fail, and say how
    /// to choose.
    /// </remarks>
    public static string? DescribeNoActiveToolsFailure(
        string modeArg,
        IReadOnlyDictionary<string, string[]> modeToToolClasses,
        HashSet<string> activeModes,
        HashSet<string> includeTools,
        HashSet<string> excludeTools)
    {
        if (ResolveActiveToolClasses(activeModes, modeToToolClasses, includeTools, excludeTools).Count > 0)
        {
            return null;
        }

        var availableModes = string.Join(", ", modeToToolClasses.Keys.OrderBy(m => m, StringComparer.OrdinalIgnoreCase));

        // The three ways to reach zero are distinguished, because the fix differs for each and
        // the operator can't tell them apart from the outside.
        if (activeModes.Count == 0 && includeTools.Count == 0)
        {
            return "No tools would be active, so the server has nothing to serve: neither --mode nor " +
                   "--include-tools was supplied (both are absent or empty). Pass --mode=all for every " +
                   $"tool, --mode=<name>[,<name>] for a subset ({availableModes}), or " +
                   "--include-tools=<ToolClassName>[,<ToolClassName>] to activate individual classes. " +
                   "Use --list-tools to print the tool surface a given combination would expose.";
        }

        if (excludeTools.Count > 0)
        {
            return "No tools would be active: --exclude-tools removed every class that --mode/" +
                   $"--include-tools selected. --mode='{modeArg}', " +
                   $"--exclude-tools={string.Join(",", excludeTools.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))}. " +
                   "Exclude always wins and is applied last, so narrow it or widen --mode. " +
                   "Use --list-tools to check a combination before launching.";
        }

        return "No tools would be active: nothing supplied to --mode/--include-tools matched a known " +
               $"mode or tool class. --mode='{modeArg}' (known modes: {availableModes}). Tool-class " +
               "names are matched with an implied \"Sentinel\" prefix, so both 'GitTools' and " +
               "'GitTools' are accepted. Use --list-tools to see valid combinations.";
    }

    /// <summary>
    /// Returns a startup warning naming every mode in <paramref name="activeModes"/> that <paramref name="modeToToolClasses"/>
    /// does not know (a typo, or a mode that was removed), together with the valid mode names; null when all are known.
    /// Such a mode is otherwise silently ignored by <see cref="ResolveActiveToolClasses"/>.
    /// </summary>
    public static string? DescribeUnknownModes(
        IReadOnlyDictionary<string, string[]> modeToToolClasses,
        HashSet<string> activeModes)
    {
        var unknown = activeModes
            .Where(m => !modeToToolClasses.ContainsKey(m))
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (unknown.Length == 0)
        {
            return null;
        }

        var validModes = string.Join(", ", modeToToolClasses.Keys.OrderBy(m => m, StringComparer.OrdinalIgnoreCase));
        return $"WARNING: unknown --mode name(s) ignored: {string.Join(", ", unknown)}. Valid modes: {validModes}.";
    }

    /// <summary>
    /// Returns a startup warning naming every <paramref name="includeTools"/> entry that is not a tool class name in
    /// <paramref name="modeToToolClasses"/> (for example a tool name such as ReadFile, which --include-tools ignores),
    /// together with the valid class names; null when all are known. Names are compared case-insensitively.
    /// </summary>
    public static string? DescribeUnknownIncludeTools(
        IReadOnlyDictionary<string, string[]> modeToToolClasses,
        HashSet<string> includeTools)
    {
        var knownClasses = new HashSet<string>(
            modeToToolClasses.Values.SelectMany(classes => classes),
            StringComparer.OrdinalIgnoreCase);
        var unknown = includeTools
            .Where(name => !knownClasses.Contains(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (unknown.Length == 0)
        {
            return null;
        }

        var validClasses = string.Join(", ", knownClasses.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        return $"WARNING: --include-tools name(s) not recognised and ignored: {string.Join(", ", unknown)}. --include-tools takes tool class names (for example GitTools), not tool names (for example Git). Valid class names: {validClasses}.";
    }

    /// <summary>
    /// Checks the no-active-tools condition and, when it applies, reports it and returns true so
    /// the caller can return without building a host. Shared by all four entry points so the
    /// message and exit behaviour can't drift between transports.
    /// </summary>
    /// <remarks>
    /// Written to stderr, never stdout: under the stdio transport stdout carries the MCP protocol
    /// stream, and a plain-text diagnostic there would corrupt the first frame the client reads ->
    /// turning a clear configuration error into a protocol parse failure. Stderr is safe on both
    /// transports, and this runs before Serilog is configured on some paths, so Console is used
    /// rather than a logger.
    /// </remarks>
    public static bool HandleNoActiveTools(string[] args, ToolsetResolveResult surface)
    {
        // A surface that failed to resolve is already halted to McpServerStatus only; its configuration problem is reported elsewhere.
        // A surface from --tools/--toolset/--toolset-file names its tools itself; the legacy mode checks apply to mode launches only.
        if (surface.ToolsetName == HaltedSurfaceName || surface.Source != ToolSurfaceSource.ModeAlias)
        {
            return false;
        }

        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        ParseArgs(args, allModes, out var modeArg, out var activeModes, out _, out _, out var includeTools, out var excludeTools, out _);
        var modeToToolClasses = ToolClassRegistry.ModeToToolClasses;

        // Unknown modes are warned about on stderr (never stdout, see above) whether or not the launch still has tools.
        var unknownModes = DescribeUnknownModes(modeToToolClasses, activeModes);
        if (unknownModes is not null)
        {
            Console.Error.WriteLine(unknownModes);
            Debug.WriteLine(unknownModes);
        }

        var unknownIncludeTools = DescribeUnknownIncludeTools(modeToToolClasses, includeTools);
        if (unknownIncludeTools is not null)
        {
            Console.Error.WriteLine(unknownIncludeTools);
            Debug.WriteLine(unknownIncludeTools);
        }

        var failure = DescribeNoActiveToolsFailure(modeArg, modeToToolClasses, activeModes, includeTools, excludeTools);
        if (failure is null)
        {
            return false;
        }

        Console.Error.WriteLine(failure);
        Debug.WriteLine(failure);
        Environment.ExitCode = 2;
        return true;
    }

    // ── Logging ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Output template shared by every Serilog file/console sink this server configures. RunId and
    /// StepId are enriched properties (see <see cref="ConfigureStdioLogging"/>/
    /// <see cref="ConfigureHttpLogging"/>/<see cref="AttachCrashHandlers"/>), and must be named here
    /// explicitly to appear in the written file -> Serilog does not print enriched properties unless
    /// the template references them. Always present (defaulting to "-" when the caller supplied
    /// none) so the column position and grep pattern never change between a correlated and an
    /// uncorrelated run.
    /// </summary>
    private const string LogOutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [Run={RunId} Step={StepId}] {Message:lj}{NewLine}{Exception}";

    /// <summary>
    /// Deletes old log files beside <paramref name="logPath"/> so the file count and age limits hold.
    /// Serilog's retainedFileCountLimit does not apply to RollingInterval.Infinite, and each start writes
    /// its own timestamped file, so this sweep enforces the limit.
    /// </summary>
    private static void SweepOldLogs(string logPath, string logFileName)
    {
        try
        {
            RuntimeStateRetention.SweepLogs(Path.GetDirectoryName(logPath)!, Path.GetFileNameWithoutExtension(logFileName), logPath, RuntimeStateRetention.LogMaxFiles, RuntimeStateRetention.LogMaxAge);
        }
        catch (Exception)
        {
            // Logging is not up yet when this runs, so a failure is swallowed rather than reported.
        }
    }

    /// <summary>
    /// Configures Serilog for stdio servers: file-only, Information level.
    /// Stdout must stay clean for the MCP stdio transport.
    /// </summary>
    /// <param name="logFileName">Base log file name; a timestamp is inserted before the extension.</param>
    /// <param name="logDirectory">Directory to write the log into. Defaults to
    /// <c>AppDomain.CurrentDomain.BaseDirectory\logs</c> when null. Created if it doesn't exist.</param>
    /// <param name="runId">Value stamped onto every log line as "Run=". Defaults to "-" when null.</param>
    /// <param name="stepId">Value stamped onto every log line as "Step=". Defaults to "-" when null.</param>
    public static string ConfigureStdioLogging(
        string logFileName = "server.log", string? logDirectory = null, string? runId = null, string? stepId = null)
    {
        var logPath = Path.Combine(ResolveLogDirectory(logDirectory), TimestampedLogFileName(logFileName));
        SweepOldLogs(logPath, logFileName);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("RunId", runId ?? "-")
            .Enrich.WithProperty("StepId", stepId ?? "-")
            .WriteTo.File(logPath, rollingInterval: RollingInterval.Infinite, outputTemplate: LogOutputTemplate)
            .CreateLogger();
        return logPath;
    }

    /// <summary>
    /// Configures Serilog for HTTP servers: file + console, Verbose level.
    /// Console output is safe because stdout is not the MCP transport.
    /// </summary>
    /// <param name="logFileName">Base log file name; a timestamp is inserted before the extension.</param>
    /// <param name="logDirectory">Directory to write the log into. Defaults to
    /// <c>AppDomain.CurrentDomain.BaseDirectory\logs</c> when null. Created if it doesn't exist.</param>
    /// <param name="runId">Value stamped onto every log line as "Run=". Defaults to "-" when null.</param>
    /// <param name="stepId">Value stamped onto every log line as "Step=". Defaults to "-" when null.</param>
    public static string ConfigureHttpLogging(
        string logFileName = "http-host.log", string? logDirectory = null, string? runId = null, string? stepId = null)
    {
        var logPath = Path.Combine(ResolveLogDirectory(logDirectory), TimestampedLogFileName(logFileName));
        SweepOldLogs(logPath, logFileName);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("RunId", runId ?? "-")
            .Enrich.WithProperty("StepId", stepId ?? "-")
            .WriteTo.File(logPath, rollingInterval: RollingInterval.Infinite, outputTemplate: LogOutputTemplate)
            .WriteTo.Console(outputTemplate: LogOutputTemplate)
            .CreateLogger();
        return logPath;
    }

    /// <summary>
    /// Parses --log-dir (either "--log-dir=path" or "--log-dir path"); returns null if absent, in
    /// which case callers fall back to their own default (see <see cref="ResolveLogDirectory"/>).
    /// </summary>
    public static string? ParseLogDirectory(string[] args) => ReadHostSetting(ServerHostSettings.LogDirSetting, args);

    /// <summary>
    /// Parses --run-id (either "--run-id=value" or "--run-id value"); returns null if absent, in
    /// which case logging falls back to "-" (see <see cref="LogOutputTemplate"/>). Not required ->
    /// a server launched without it (e.g. an interactive VS Code session) logs and runs exactly as
    /// before.
    /// </summary>
    public static string? ParseRunId(string[] args) => ReadHostSetting(ServerHostSettings.RunIdSetting, args);

    /// <summary>
    /// Parses --step-id (either "--step-id=value" or "--step-id value"); returns null if absent,
    /// same fallback behaviour as <see cref="ParseRunId"/>.
    /// </summary>
    public static string? ParseStepId(string[] args) => ReadHostSetting(ServerHostSettings.StepIdSetting, args);

    /// <summary>
    /// Resolves the effective log directory: <paramref name="logDirectory"/> when supplied
    /// otherwise <see cref="ServerInstancePaths.LogsDir"/> (the working directory's <c>logs</c> folder;
    /// the binary directory unless <c>--working-dir</c> was given). Created if missing.
    /// </summary>
    private static string ResolveLogDirectory(string? logDirectory)
    {
        var resolved = string.IsNullOrWhiteSpace(logDirectory)
            ? ServerInstancePaths.Current.LogsDir
            : logDirectory;
        Directory.CreateDirectory(resolved);
        return resolved;
    }

    /// <summary>
    /// Inserts a yyyyMMdd-HHmmss timestamp and the process id before the file extension so each server
    /// start gets a fresh log file (server-&lt;stamp&gt;-&lt;pid&gt;.log), even for two instances started
    /// within the same second.
    /// </summary>
    private static string TimestampedLogFileName(string logFileName)
    {
        var extension = Path.GetExtension(logFileName);
        var stem = Path.GetFileNameWithoutExtension(logFileName);
        return $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}{extension}";
    }

    // ── Crash handlers ────────────────────────────────────────────────────────

    /// <summary>
    /// Attaches AppDomain and TaskScheduler unhandled-exception handlers.
    /// Logs to Serilog and writes a crash.log file in the logs directory.
    /// Safe to call for both stdio and HTTP hosts; does not write to stdout.
    /// </summary>
    /// <param name="logDirectory">Directory to write crash.log into. Defaults to
    /// <c>AppDomain.CurrentDomain.BaseDirectory\logs</c> when null, matching
    /// <see cref="ConfigureStdioLogging"/>/<see cref="ConfigureHttpLogging"/>.</param>
    /// <param name="runId">Value stamped onto each crash.log entry. Defaults to "-" when null.</param>
    /// <param name="stepId">Value stamped onto each crash.log entry. Defaults to "-" when null.</param>
    public static void AttachCrashHandlers(string? logDirectory = null, string? runId = null, string? stepId = null)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject as Exception;
            Log.Fatal(ex, "UNHANDLED EXCEPTION (IsTerminating={IsTerminating}): {Message}",
                e.IsTerminating, ex?.Message ?? e.ExceptionObject?.ToString());
            try
            {
                var crashPath = Path.Combine(ResolveLogDirectory(logDirectory), "crash.log");
                File.AppendAllText(crashPath,
                    $"\n[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] CRASH (IsTerminating={e.IsTerminating}) [Run={runId ?? "-"} Step={stepId ?? "-"}]\n" +
                    (ex?.ToString() ?? e.ExceptionObject?.ToString() ?? "unknown") + "\n");
            }
            catch { /* best effort */ }
            Log.CloseAndFlush();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Warning(e.Exception, "Unobserved task exception (suppressed): {Message}", e.Exception.Message);
            e.SetObserved();
        };
    }

    // ── Stopped-by-script marker ──────────────────────────────────────────────

    /// <summary>
    /// Checks <see cref="ServerInstancePaths.StopMarkerPath"/> (with --working-dir: inside the working
    /// directory; otherwise one level above the binary directory, e.g. bin-vscode\<instance-id>\ for a
    /// per-window stdio build whose exe lives in ...\Advanced\) for a marker file left by
    /// roslynsentinel-vscode-control.ps1's stopallstdio/stopallhttp/stopalltypes actions, which write
    /// it immediately before calling Stop-Process on this exact process. Consumed (read then deleted)
    /// rather than left in place, so a stale marker from a previous life of this instance-id folder
    /// can never be mistaken for a marker describing the CURRENT process's own shutdown - by the time
    /// this runs, this process is the one that just started, so any marker found here necessarily
    /// describes what happened to the previous occupant of this path. Read once at startup and cached
    /// by the caller (see StoppedByScriptMarker DI registration) rather than re-read per call, since a
    /// marker can only ever apply to how THIS process came to exist, not to anything that happens
    /// during its lifetime.
    /// </summary>
    public static string? ReadAndConsumeStoppedByScriptMarker()
    {
        try
        {
            var markerPath = ServerInstancePaths.Current.StopMarkerPath;
            if (!File.Exists(markerPath))
            {
                return null;
            }

            var contents = File.ReadAllText(markerPath);
            File.Delete(markerPath);
            return contents;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read/consume stopped-by-script marker; ignoring.");
            return null;
        }
    }

    // ── DI logger registration ────────────────────────────────────────────────

    /// <summary>
    /// Registers Serilog as the ILoggerFactory / ILogger<T> provider in DI.
    /// Call after <see cref="ConfigureStdioLogging"/> or <see cref="ConfigureHttpLogging"/>.
    /// </summary>
    public static void RegisterSerilogLoggerFactory(IServiceCollection services)
    {
        services.AddSingleton<ILoggerFactory>(new SerilogLoggerFactory(Log.Logger));
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
    }

    // ── ValidateOnBuild ───────────────────────────────────────────────────────

    /// <summary>
    /// Enables eager DI graph validation at BuildTool() time so missing or
    /// mis-registered services surface as a hard startup failure instead of
    /// a runtime exception on first tool invocation.
    /// </summary>
    public static void EnableValidateOnBuild(HostApplicationBuilder builder)
    {
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        }));
    }

    // ── Debug smoke-resolve ───────────────────────────────────────────────────

    /// <summary>
    /// DEBUG only: force-constructs each tool type in <paramref name="toolTypes"/> that
    /// <paramref name="activeToolClasses"/> says was registered, so constructor-body throws
    /// surface here rather than on first tool call. No-op in Release builds.
    /// </summary>
    /// <remarks>
    /// Skipping types that were never registered is the point of taking
    /// <paramref name="activeToolClasses"/>. This check previously resolved its whole list
    /// unconditionally, which meant any narrower <c>--include-tools</c>/<c>--mode</c> selection
    /// crashed at startup complaining about a type the operator had deliberately not asked for ->
    /// the caller's own comment above each ActiveToolTypes list predicted exactly this. Callers
    /// that reach zero active classes are caught earlier by
    /// <see cref="DescribeNoActiveToolsFailure"/>, so an empty set here is not treated as an error.
    ///
    /// The failure is reported via <see cref="ServiceProviderServiceExtensions.GetRequiredService"/>
    /// rather than a null check on GetService: the original discarded the real reason (the
    /// unresolvable *dependency*) and reported only the outer tool type, which sent diagnosis to
    /// the wrong place.
    /// </remarks>
    [System.Diagnostics.Conditional("DEBUG")]
    public static void SmokeResolveToolTypes(
        IServiceProvider services,
        IEnumerable<Type> toolTypes,
        HashSet<string> activeToolClasses)
    {
        foreach (var toolType in toolTypes)
        {
            if (!activeToolClasses.Contains(toolType.Name))
            {
                continue;
            }

            try
            {
                services.GetRequiredService(toolType);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Tool class '{toolType.Name}' is active but could not be constructed. One of its " +
                    $"dependencies is not registered - see the inner exception for which. {ex.Message}",
                    ex);
            }
        }
    }

    // ── Startup log line ─────────────────────────────────────────────────────

    /// <summary>
    /// Logs the standard "server starting" message and Debug.WriteLine stamp.
    /// </summary>
    public static void LogStartup<TProgram>(
        ILogger<TProgram> logger,
        string logPath,
        HashSet<string> activeModes,
        string modeArg,
        HashSet<string>? includeTools = null,
        HashSet<string>? excludeTools = null,
        OperatingMode operatingMode = OperatingMode.Production)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            // OperatingMode is logged explicitly (and names the doc root it selects) because a
            // testing-mode server reading production docs -> or the reverse -> is otherwise only
            // detectable by noticing that ProjectDocTool returned the wrong file.
            logger.LogInformation(
                "Roslyn Sentinel MCP Server starting. Modes: {Modes} (from --mode={ModeArg}) | IncludeTools: {IncludeTools} | ExcludeTools: {ExcludeTools} | OperatingMode: {OperatingMode} (ProjectDoc root: {DocRoot}) | Binary: {BinaryPath} (PID {Pid})",
                string.Join(", ", activeModes), modeArg,
                includeTools is { Count: > 0 } ? string.Join(", ", includeTools) : "(none)",
                excludeTools is { Count: > 0 } ? string.Join(", ", excludeTools) : "(none)",
                operatingMode,
                operatingMode == OperatingMode.Testing ? "docs/current/evals/" : "docs/",
                ServerBuildInfo.BinaryPath, ServerBuildInfo.Pid);
        }

        Debug.WriteLine($"[RoslynSentinel] PID={Environment.ProcessId} | Log={logPath}");
        Debug.WriteLine($"IsInputRedirected: {Console.IsInputRedirected}");
        Debug.WriteLine($"IsOutputRedirected: {Console.IsOutputRedirected}");
    }
}