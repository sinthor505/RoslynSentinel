using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.BuildModel;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the DiagnosticEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// Both producers are driven through Build(level: quickBuild), the tool that hosts them: GetFileDiagnosticsAsync (scope file) and
// GetProjectDiagnosticsAsync (scope project). A near-miss name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets
// the no-similar-name fact, and a refused call writes nothing (a quick build never writes, so the file text is compared before and after).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DiagnosticMissTests
{
    private const string FileName = "Calc.cs";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // Runs one refused call: a NotFound error and the file untouched. Returns the error text.
    private static async Task<string> RunMissAsync(Func<InMemoryWorkspace, Task<ResultError?>> call)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var error = await call(workspace);
        Assert.That(error, Is.Not.Null, "the call must be refused");
        Assert.That(error!.ErrorCode, Is.EqualTo(nameof(FailureCode.NotFound)), error.Message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        return error.Message ?? string.Empty;
    }

    private static Task<ResultError?> QuickBuildAsync(InMemoryWorkspace w, ScopeLevel scope, string scopeName) =>
        ServiceError.CaptureAsync(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(w.Manager).WorkspaceBuildTest.Build(reason: "test message", level: BuildVerifyLevel.quickBuild, scope: scope, scopeName: scopeName));

    // ---- Build(scope: file): GetFileDiagnosticsAsync ----

    [Test]
    [Category("DiagnosticEngine")]
    public async Task BuildFile_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(w => QuickBuildAsync(w, ScopeLevel.file, w.PathOf("Calcs.cs")));
        Assert.That(message, Does.Contain("was not found in the loaded solution"));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Calc.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("DiagnosticEngine")]
    public async Task BuildFile_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(w => QuickBuildAsync(w, ScopeLevel.file, w.PathOf("Zzzqqq.cs")));
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- Build(scope: project): GetProjectDiagnosticsAsync ----

    [Test]
    [Category("DiagnosticEngine")]
    public async Task BuildProject_MisspeltProject_OffersTheNearProjectAsync()
    {
        var message = await RunMissAsync(w => QuickBuildAsync(w, ScopeLevel.project, "InMemoryProjct"));
        Assert.That(message, Does.Contain("Did you mean 'InMemoryProject'? Retry with scopeName: 'InMemoryProject'."), "The retry names Build's own parameter.");
        Assert.That(message, Does.Contain("Loaded projects: InMemoryProject."));
        Assert.That(message, Does.Contain("'InMemoryProjct'"), "The name the caller passed is echoed.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("DiagnosticEngine")]
    public async Task BuildProject_NoSimilarProject_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(w => QuickBuildAsync(w, ScopeLevel.project, "Zzz.Missing"));
        Assert.That(message, Does.Contain("No loaded project has a similar name to 'Zzz.Missing'."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }
}
