using RoslynSentinel.Tests.ModelEval.ImplementationScenarios;
using RoslynSentinel.Tests.ModelEval.ImplementationScenarios.ErrorRecovery;
using RoslynSentinel.Tests.ModelEval.ImplementationScenarios.Transcription;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Model-free checks of the SweepNamedSitesSlip public-signature ExtraCheck. The fixture is the Merger.cs of run 112
/// 20261127-022933-876, which passed grading although it retyped every swept public method from Dictionary&lt;FilePath, string&gt;
/// to DocumentChangeSet (only the changed signature lines are kept; the golden keeps the return types).
/// </summary>
[TestFixture]
internal class SweepNamedSitesSlipSignatureCheckTests
{
    private const string GoldenMerger = """
        namespace ContosoOrders.Evals.SweepConstructionSites;

        public static class Merger
        {
            public static Dictionary<FilePath, string> Merge(Dictionary<FilePath, string> a, Dictionary<FilePath, string> b)
            {
                var merged = new DocumentChangeSet(a);
                return merged;
            }

            public static Dictionary<FilePath, string> MergeAll(IEnumerable<Dictionary<FilePath, string>> sets)
            {
                var all = new DocumentChangeSet();
                return all;
            }

            public static Dictionary<FilePath, string> Combine()
            {
                return Merge(new DocumentChangeSet(), new DocumentChangeSet { ["m.cs"] = "m" });
            }

            private static Dictionary<FilePath, string> Hidden() => new DocumentChangeSet();
        }
        """;

    // The run's tree: the three public return types retyped (the lines changed in step-1.golden.diff).
    private const string Run112Merger = """
        namespace ContosoOrders.Evals.SweepConstructionSites;

        public static class Merger
        {
            public static DocumentChangeSet Merge(Dictionary<FilePath, string> a, Dictionary<FilePath, string> b)
            {
                var merged = new DocumentChangeSet(a);
                return merged;
            }

            public static DocumentChangeSet MergeAll(IEnumerable<Dictionary<FilePath, string>> sets)
            {
                var all = new DocumentChangeSet();
                return all;
            }

            public static DocumentChangeSet Combine()
            {
                return Merge(new Dictionary<FilePath, string>(), new Dictionary<FilePath, string> { ["m.cs"] = "m" });
            }

            private static Dictionary<FilePath, string> Hidden() => new DocumentChangeSet();
        }
        """;

    [Test]
    public void FindChangedPublicSignature_UnchangedSignatures_ReturnsNull()
    {
        // Only a body changed and the layout differs: still the same signatures.
        var bodyEdited = GoldenMerger.Replace("var merged = new DocumentChangeSet(a);", "var merged = new Dictionary<FilePath, string>(a);")
            .Replace("public static", "public   static");

        Assert.That(SweepNamedSitesSlipScenario.FindChangedPublicSignature(GoldenMerger, GoldenMerger), Is.Null);
        Assert.That(SweepNamedSitesSlipScenario.FindChangedPublicSignature(GoldenMerger, bodyEdited), Is.Null);
    }

    [Test]
    public void FindChangedPublicSignature_Run112Retyping_NamesTheChangedSignature()
    {
        var failure = SweepNamedSitesSlipScenario.FindChangedPublicSignature(GoldenMerger, Run112Merger);

        Assert.That(failure, Is.Not.Null);
        Assert.That(failure, Does.Contain("Merger.Merge(Dictionary<FilePath,string>,Dictionary<FilePath,string>)"));
        Assert.That(failure, Does.Contain("Dictionary<FilePath,string>").And.Contain("DocumentChangeSet"));
    }

    [Test]
    public void FindChangedPublicSignature_ChangedParameterType_IsReportedAsRemoved()
    {
        var changed = GoldenMerger.Replace("MergeAll(IEnumerable<Dictionary<FilePath, string>> sets)", "MergeAll(IEnumerable<DocumentChangeSet> sets)");

        var failure = SweepNamedSitesSlipScenario.FindChangedPublicSignature(GoldenMerger, changed);

        Assert.That(failure, Does.Contain("Merger.MergeAll("));
    }

    // The wiring: the step's ExtraCheck runs over the real golden Merger.cs written to a temporary solution directory.
    [Test]
    public async Task Step1ExtraCheck_PassesOnTheGolden_AndFailsOnRetypedReturnType()
    {
        var step = SweepNamedSitesSlipScenario.Definition.Steps[0];
        var mergerPath = SweepConstructionSitesScenario.TargetPaths.Single(path => path.EndsWith("Merger.cs", StringComparison.Ordinal));
        var goldenText = step.GoldenFiles[mergerPath];
        const string Original = "public static Dictionary<FilePath, string> Merge(";
        Assert.That(goldenText, Does.Contain(Original), "the golden Merger.cs no longer spells Merge this way; update this test");
        var retyped = goldenText.Replace(Original, "public static DocumentChangeSet Merge(");

        Assert.That(step.ExtraCheck, Is.Not.Null);
        Assert.That(await RunExtraCheckAsync(step, mergerPath, goldenText), Is.Null);

        var failure = await RunExtraCheckAsync(step, mergerPath, retyped);
        Assert.That(failure, Does.Contain("Merger.Merge(").And.Contain("DocumentChangeSet"));
    }

    private static async Task<string?> RunExtraCheckAsync(ImplementationScenarioStep step, string mergerPath, string mergerText)
    {
        var directory = Path.Combine(Path.GetTempPath(), "SweepNamedSitesSlipSignatureCheck-" + Guid.NewGuid().ToString("N"));
        try
        {
            // The other swept files are the golden as it is; only Merger.cs varies.
            foreach (var (path, text) in step.GoldenFiles)
            {
                var full = Path.Combine(directory, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, path == mergerPath ? mergerText : text);
            }

            var context = new ImplementationScenarioCheckContext(
                directory,
                FinalMessage: null,
                ChangedPaths: Array.Empty<string>(),
                SeedFiles: new Dictionary<string, string>(),
                CancellationToken: CancellationToken.None);
            return await step.ExtraCheck!(context);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
