using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Tools.Core;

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

    private static readonly string[] ToolAssemblyNames =
    {
        "RoslynSentinel.Tools.Basic", "RoslynSentinel.Tools.Advanced", "RoslynSentinel.Tools.Experimental", "RoslynSentinel.Server.Advanced",
    };

    [Test]
    public void Scan_MatchesBaseline()
    {
        var repoRoot = FindRepoRoot();
        var baselinePath = Path.Combine(repoRoot, BaselineRelativePath);
        var (scanned, envelopeTools) = Collect(LoadedToolTypes());
        Assert.That(scanned, Is.GreaterThan(0), "no [McpServerTool] methods discovered: a tool assembly was not loaded");

        TestContext.Out.WriteLine($"scanned {scanned} tool methods; envelope-returning {envelopeTools.Count}");

        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            WriteBaseline(baselinePath, envelopeTools);
            return;
        }

        var baseline = LoadBaseline(baselinePath);
        var current = envelopeTools.ToHashSet(StringComparer.Ordinal);
        var drift = DescribeBaselineDrift(current, baseline);
        Assert.That(drift, Is.Null, drift);
    }

    // The compare/format half of Scan_MatchesBaseline. Returns null when the sets match, else one line per drifted entry
    // (new envelope-returning tools first, then stale baseline entries, each group in ordinal order) and how to resolve it.
    private static string? DescribeBaselineDrift(IReadOnlySet<string> current, IReadOnlySet<string> baseline)
    {
        var problems = new List<string>();
        foreach (var line in current.Where(line => !baseline.Contains(line)).OrderBy(line => line, StringComparer.Ordinal))
        {
            problems.Add("new envelope-returning tool (not in baseline): " + line);
        }

        foreach (var line in baseline.Where(line => !current.Contains(line)).OrderBy(line => line, StringComparer.Ordinal))
        {
            problems.Add("baseline entry no longer returns an envelope (remove it): " + line);
        }

        if (problems.Count == 0)
        {
            return null;
        }

        problems.Add("Return the plain result (or throw) instead of SentinelCallToolResult<T>; if the envelope is deliberate, add the line to " + BaselineRelativePath + ".");
        problems.Add("To rewrite the baseline from the current scan: set " + UpdateEnvVar + "=1 and run ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline.");
        return string.Join(Environment.NewLine, problems);
    }

    private static IEnumerable<Type> LoadedToolTypes()
    {
        foreach (var name in ToolAssemblyNames)
        {
            foreach (var type in Assembly.Load(name).GetTypes())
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

    private static HashSet<string> LoadBaseline(string path)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return result;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            result.Add(line);
        }

        return result;
    }

    private static void WriteBaseline(string path, List<string> envelopeTools)
    {
        var lines = new List<string>
        {
            "# Envelope-returning tools: ratchet baseline for ToolEnvelopeReturnRatchetTests.",
            "# A [McpServerTool] method whose return is SentinelCallToolResult<T> (after Task/ValueTask) is listed here.",
            "# This file may only shrink; migrate a tool to return its plain result and remove its line.",
            "# Refresh after a migration: set ROSLYNSENTINEL_UPDATE_TOOL_ENVELOPE_BASELINE=1 and run",
            "# ToolEnvelopeReturnRatchetTests.Scan_MatchesBaseline. Line format: <DeclaringType>.<Method>",
        };
        lines.AddRange(envelopeTools
            .Distinct(StringComparer.Ordinal)
            .OrderBy(line => line, StringComparer.Ordinal));
        File.WriteAllLines(path, lines);
    }
}
