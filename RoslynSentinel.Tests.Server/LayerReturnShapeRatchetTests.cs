using System.Reflection;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tests.Server;

// Ratchet for the return shape of public methods on Engine and Service classes (design_result_taxonomy.md, rule 2).
// A violating method returns a named type that does not implement IOperationSuccess, a collection, a primitive, a
// tuple, object or an other shape. Each layer has its own baseline that may only shrink.
// Refresh (removes stale lines only): set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run the filter
// FullyQualifiedName~LayerReturnShapeRatchetTests.
[TestFixture]
[Category("Ratchet")]
public class LayerReturnShapeRatchetTests
{
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES";
    private const string RuleReference = "docs/current/design/design_result_taxonomy.md, rule 2";
    private const string EngineBaselineRelativePath = "docs/known-engine-return-shapes.txt";
    private const string ServiceBaselineRelativePath = "docs/known-service-return-shapes.txt";
    private const string EngineLayerText = "engine layer (Git and Engines.*)";
    private const string ServiceLayerText = "service layer (Services.*)";

    public sealed record ProbeResult : IOperationResult
    {
        public ResultStatus Status => ResultStatus.Success;
    }

    public sealed class ProbeEngine
    {
        public string Title() => "probe";

        public Task Run() => Task.CompletedTask;

        public ProbeResult Probe() => new();
    }

    [Test]
    public void EngineLayer_MatchesBaseline()
    {
        AssertLayerMatchesBaseline(ResultLayer.Engine, EngineLayerText, nameof(EngineLayer_MatchesBaseline), EngineBaselineRelativePath);
    }

    [Test]
    public void ServiceLayer_MatchesBaseline()
    {
        AssertLayerMatchesBaseline(ResultLayer.Service, ServiceLayerText, nameof(ServiceLayer_MatchesBaseline), ServiceBaselineRelativePath);
    }

    [Test]
    public void SyntheticEngineWithAStringMethod_IsReportedAsANewViolation()
    {
        var methods = LayerOperationScan.Operations(new[] { typeof(ProbeEngine) });

        var drift = RatchetBaselineFile.Compare(ViolationLines(methods), Array.Empty<string>());

        Assert.That(drift.NewEntries, Is.EqualTo(new[] { "ProbeEngine.Title | primitive" }));
    }

    private static void AssertLayerMatchesBaseline(ResultLayer layer, string layerText, string test, string relativePath)
    {
        var repoRoot = RepoRootLocator.Find(AppContext.BaseDirectory);
        var path = Path.Combine(repoRoot, relativePath);
        var names = LayerOperationScan.ProjectNames(repoRoot, layer);
        Assert.That(names, Is.Not.Empty, $"no {layerText} project found under {repoRoot}");

        var methods = new List<OperationMethod>();
        foreach (var name in names)
        {
            Assembly assembly;
            try
            {
                assembly = Assembly.Load(new AssemblyName(name));
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                Assert.Fail($"{name} could not be loaded: the project is not in the Tests.Server output.");
                return;
            }

            methods.AddRange(LayerOperationScan.Operations(assembly.GetTypes()));
        }

        Assert.That(methods.Count, Is.GreaterThan(0), $"no public methods scanned in the {layerText}");

        var violations = ViolationLines(methods);
        WriteSummary(layerText, methods);

        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            var refusal = RatchetBaselineFile.TryRewrite(path, BaselineFileLines(layerText, test, methods));
            Assert.That(refusal, Is.Null, refusal);
            return;
        }

        var drift = RatchetBaselineFile.Compare(violations, RatchetBaselineFile.Load(path));
        Assert.That(drift.IsEmpty, Is.True, RatchetBaselineFile.Describe(drift, WordingFor(test, relativePath)));
    }

    private static IReadOnlyList<string> ViolationLines(IEnumerable<OperationMethod> methods)
    {
        return methods
            .Where(IsViolating)
            .Select(method => $"{method.TypeName}.{method.MethodName} | {LabelOf(method)}")
            .ToList();
    }

    private static IReadOnlyList<string> BaselineFileLines(string layerText, string test, IReadOnlyList<OperationMethod> methods)
    {
        var violating = methods.Where(IsViolating).ToList();
        var lines = new List<string>
        {
            $"# Known return-shape violations of the {layerText}: baseline for LayerReturnShapeRatchetTests.{test}.",
            $"# Rule: {RuleReference}. A public method of a class named *Engine or *Service returns a named record that implements IOperationSuccess, or nothing, or throws. Roslyn types and collections of them are exempt.",
            $"# This file may only shrink. To remove lines that no longer violate, set {UpdateEnvVar}=1 and run the test.",
            "# A new line is added by editing this file.",
            "# Line format: <Type>.<Method> | <class>. Overloads repeat the line. Lines are grouped by assembly.",
            CountsLine(violating.Count, CountsText(violating)),
        };

        foreach (var assembly in violating.GroupBy(method => method.AssemblyShortName, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var assemblyMethods = assembly.ToList();
            lines.Add($"# -- {assembly.Key} ({assemblyMethods.Count}: {CountsText(assemblyMethods)})");
            lines.AddRange(ViolationLines(assemblyMethods).OrderBy(line => line, StringComparer.Ordinal));
        }

        return lines;
    }

    private static string CountsLine(int total, string labelCounts)
    {
        return labelCounts.Length > 0 ? $"# Counts: total {total}; {labelCounts}" : $"# Counts: total {total}";
    }

    private static void WriteSummary(string layerText, IReadOnlyList<OperationMethod> methods)
    {
        var violating = methods.Where(IsViolating).ToList();
        TestContext.Out.WriteLine($"{layerText}: {methods.Count} methods scanned, {violating.Count} violations ({CountsText(violating)})");
        foreach (var assembly in methods.GroupBy(method => method.AssemblyShortName, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var assemblyViolations = assembly.Where(IsViolating).ToList();
            TestContext.Out.WriteLine($"  {assembly.Key}: {assembly.Count()} methods, {assemblyViolations.Count} violations ({CountsText(assemblyViolations)})");
        }
    }

    private static string CountsText(IEnumerable<OperationMethod> violations)
    {
        return string.Join(", ", violations
            .GroupBy(LabelOf, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key} {group.Count()}"));
    }

    private static BaselineWording WordingFor(string test, string path)
    {
        return new BaselineWording(
            "new violation (not in baseline): ",
            "baseline entry no longer violates (remove it): ",
            $"Options: return a named record that implements IOperationSuccess ({RuleReference}); make the method non-public if no higher layer calls it; if the method was renamed, change its line in {path}; or add the line to {path} as an accepted exception.",
            $"Those methods comply now, so their lines leave {path}.",
            $"To remove stale lines: set {UpdateEnvVar}=1 and run LayerReturnShapeRatchetTests.{test}. The rewrite refuses to add a line.");
    }

    private static bool IsViolating(OperationMethod method)
    {
        return ReturnShapeClassifier.IsViolation(ReturnShapeClassifier.Classify(method.ReturnType));
    }

    private static string LabelOf(OperationMethod method)
    {
        return ReturnShapeClassifier.Label(ReturnShapeClassifier.Classify(method.ReturnType));
    }
}
