// Parity proof for the ModelEval shipped toolsets (plan_json_toolset_definitions Step 7): eval-lean and eval-full resolve to
// the surfaces the ModelEval harness serves today. Set equality only; goldens are read, never written.
using System.Runtime.CompilerServices;

using RoslynSentinel.Common.AgentLoop;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.ModelEval;

[TestFixture]
public class EvalToolsetParityTests
{
    private static ToolsetResolveResult Resolve(string name) =>
        ToolsetResolver.Resolve(ToolsetFileLoader.LoadShipped(name), ToolSurfaceSource.Shipped,
            ToolsetFileLoader.TryLoadShipped, DeclaredToolCatalog.Instance);

    private static string GoldenFolder([CallerFilePath] string callerFile = "") =>
        Path.Combine(Path.GetDirectoryName(callerFile)!, ToolSurfaceGolden.GoldenFolderName);

    /// <summary>Set comparison with the names only on each side listed in the failure message.</summary>
    private static void AssertSameSet(string label, IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var expectedSet = new HashSet<string>(expected, StringComparer.Ordinal);
        var actualSet = new HashSet<string>(actual, StringComparer.Ordinal);
        var onlyActual = actualSet.Except(expectedSet, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var onlyExpected = expectedSet.Except(actualSet, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(onlyActual, Is.Empty, $"{label}: resolved but not in the expected set");
            Assert.That(onlyExpected, Is.Empty, $"{label}: in the expected set but not resolved");
        }
    }

    [Test]
    public void EvalLean_EqualsTheHarnessDefaultLeanCase()
    {
        var golden = ToolSurfaceGolden.ReadCaseNames(GoldenFolder(), "eval-Harness default, toolset=lean");

        AssertSameSet("eval-lean", golden, Resolve("eval-lean").EnabledToolNames);
    }

    [Test]
    public void EvalLean_ServesNoStatusOrControlTool()
    {
        var names = Resolve("eval-lean").EnabledToolNames;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(names, Does.Not.Contain("McpServerStatus"));
            Assert.That(names, Does.Not.Contain("McpToolSearch"));
            Assert.That(names, Does.Not.Contain("McpToolsetControl"));
        }
    }

    [Test]
    public void EvalFull_EqualsTheHarnessDefaultFullCase()
    {
        var golden = ToolSurfaceGolden.ReadCaseNames(GoldenFolder(), "eval-Harness default, toolset=full");

        AssertSameSet("eval-full", golden, Resolve("eval-full").EnabledToolNames);
    }
}
