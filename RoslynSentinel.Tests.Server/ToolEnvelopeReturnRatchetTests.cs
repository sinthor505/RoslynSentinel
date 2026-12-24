using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// Ratchet for envelope-returning tools (plan_tool_response_route.md Step 5). A [McpServerTool] method whose declared
// return type, after unwrapping Task<T>/ValueTask<T>, is SentinelCallToolResult<T> still builds its own envelope; it is
// listed in the baseline until it migrates to returning the plain result. New envelope-returning tools fail, and a
// baseline line that no longer returns an envelope fails too, so the baseline only ratchets down.
// Refresh after a migration: set ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE=1 and run Scan_MatchesBaseline, then rerun it plain.
[TestFixture]
[Category("Ratchet")]
public class ToolEnvelopeReturnRatchetTests
{
    private const string BaselineRelativePath = "docs/known-envelope-returning-tools.txt";
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE";

    private static readonly BaselineWording Wording = new(
        "new envelope-returning tool (not in baseline): ",
        "baseline entry no longer returns an envelope (remove it): ",
        "Return the plain result (or throw) instead of SentinelCallToolResult<T>; if the envelope is deliberate, add the line to " + BaselineRelativePath + ".",
        string.Empty,
        "To remove stale lines: set " + UpdateEnvVar + "=1 and run ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline. The rewrite refuses to add a line.");

    private static readonly string[] BaselineHeader =
    [
        "# Envelope-returning tools: ratchet baseline for ToolEnvelopeReturnRatchetTests.",
        "# A [McpServerTool] method whose return is SentinelCallToolResult<T> (after Task/ValueTask) is listed here.",
        "# This file may only shrink; migrate a tool to return its plain result and remove its line.",
        "# Refresh after a migration: set ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE=1 and run",
        "# ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline. Line format: <DeclaringType>.<Method>",
    ];

    [Test]
    public void Scan_MatchesBaseline()
    {
        var repoRoot = FindRepoRoot();
        var baselinePath = Path.Combine(repoRoot, BaselineRelativePath);
        var (scanned, envelopeTools) = Collect(LoadedToolTypes());
        Assert.That(scanned, Is.GreaterThan(0), "no [McpServerTool] methods discovered: a tool assembly was not loaded");

        TestContext.Out.WriteLine($"scanned {scanned} tool methods; envelope-returning {envelopeTools.Count}");

        var current = envelopeTools
            .Distinct(StringComparer.Ordinal)
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToList();
        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            Assert.That(RatchetBaselineFile.TryRewrite(baselinePath, BaselineHeader.Concat(current).ToList()), Is.Null);
            return;
        }

        var drift = RatchetBaselineFile.Describe(RatchetBaselineFile.Compare(current, RatchetBaselineFile.Load(baselinePath)), Wording);
        Assert.That(drift, Is.Null, drift);
    }

    private static IEnumerable<Type> LoadedToolTypes()
    {
        foreach (var assembly in RoslynSentinel.Server.Advanced.DeclaredToolCatalog.ToolAssemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
                {
                    yield return type;
                }
            }
        }
    }

    private static (int Scanned, List<string> EnvelopeTools) Collect(IEnumerable<Type> toolTypes)
    {
        var scanned = 0;
        var envelopeTools = new List<string>();
        foreach (var type in toolTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (!Attribute.IsDefined(method, typeof(McpServerToolAttribute)))
                {
                    continue;
                }

                scanned++;
                if (ReturnsEnvelope(method.ReturnType))
                {
                    envelopeTools.Add($"{type.Name}.{method.Name}");
                }
            }
        }

        return (scanned, envelopeTools);
    }

    // True when the declared return, after unwrapping Task<T>/ValueTask<T>, is SentinelCallToolResult<T>.
    private static bool ReturnsEnvelope(Type declaredReturn)
    {
        var type = declaredReturn;
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Task<>) || definition == typeof(ValueTask<>))
            {
                type = type.GetGenericArguments()[0];
            }
        }

        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(SentinelCallToolResult<>);
    }

    private static string FindRepoRoot() => RepoRootLocator.Find(AppContext.BaseDirectory);
}
