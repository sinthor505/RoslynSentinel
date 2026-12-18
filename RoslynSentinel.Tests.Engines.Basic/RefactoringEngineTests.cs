// Battery #12 -> CodeStyleEngine / SyntaxUpgradeEngine / ModernizationEngine / BasicRefactoringEngine
// All engines in this battery require SentinelConfiguration, which defaults all features to enabled.

using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class RefactoringEngineTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private BasicRefactoringEngine _engine = null!;
    private SignatureEditEngine _signatureEditEngine = null!;
    private ChangeSignatureEngine _changeSignatureEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<SignatureEditEngine>(_workspaceManager);
        _changeSignatureEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<ChangeSignatureEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    [Test]
    public async Task FormatDocument_MissingFile_ThrowsNotFound()
    {
        // NOTE: FormatDocumentAsync is dead code (no production caller; owner decision 2026-10-22). This test is kept as-is; do not re-investigate.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Code.cs", "public class C { }")]);
        _workspaceManager.SetTestSolution(solution);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FormatDocumentAsync("DoesNotExist.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task FormatDocument_ValidFile_ReturnsFormattedText()
    {
        // NOTE: FormatDocumentAsync is dead code (no production caller; owner decision 2026-10-22). This test is kept as-is; do not re-investigate.
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Code.cs", "public class C{void M(){var x=1;}}")]);
        _workspaceManager.SetTestSolution(solution);

        var result = await _engine.FormatDocumentAsync("Code.cs");

        Assert.That(result.UpdatedText, Is.Not.Empty, "Formatted text should not be empty");
        Assert.That(result.UpdatedText, Does.Contain("class C"), "Class declaration should remain");
        Assert.That(result.UpdatedText, Does.Contain("var x = 1;"), "Formatter should normalize spacing around operators");
    }

    [Test]
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    [Category("ExistingParameterSpec")] // sentinel:auto-category
    public async Task ChangeSignature_TwoParameterMethod_ReordersParameters()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj",
            [("Calc.cs", "public class Calc { public int Add(int a, int b) { return a + b; } }")]);
        _workspaceManager.SetTestSolution(solution);

        // Swap parameters: new order [1, 0] means b comes first
        var result = await _changeSignatureEngine.ChangeSignatureAsync("Calc.cs", "Add", new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) });
        var changes = result.Changes;

        Assert.That(changes, Is.Not.Empty, "Should return pending changes dict");
        var updatedContent = changes.Values.First();
        // After reorder, parameter b should precede a
        var bIndex = updatedContent.IndexOf("int b", StringComparison.Ordinal);
        var aIndex = updatedContent.IndexOf("int a", StringComparison.Ordinal);
        Assert.That(bIndex, Is.LessThan(aIndex), "Reordered: b should appear before a in parameter list");
    }
}
