using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Characterization of ChangeSignatureEngine.ChangeSignatureAsync ahead of the phase extraction in plan_change_signature_phase_extraction.md:
/// a new parameter without a default, the skipped-site cap, the order of the changed files, and two best-effort cases. Each asserts the
/// outcome and structured fields (the thrown refusal, its detail and facts); the refusal wording is asserted only for the cap remainder.
/// </summary>
[TestFixture]
public class ChangeSignaturePhaseCharacterizationTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ChangeSignatureEngine _changeSignatureEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _changeSignatureEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<ChangeSignatureEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetFiles(params (string, string)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task NonWrapper_NewParameterWithoutDefault_IsRefused()
    {
        SetFiles(("Pair.cs", "public class Pair { public void Set(int a, int b) {} }"));

        // A new parameter without a default is refused when the old signature is not kept.
        var refusal = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(() => _changeSignatureEngine.ChangeSignatureAsync(
            "Pair.cs",
            "Set",
            new SignatureParameterSpec[] { new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("c", "int", "") }));

        Assert.That(refusal!.StructuredDetail, Is.Null, "The refusal is decided before any call site is planned");
        Assert.That(refusal.Facts, Is.Empty, "There is no defaultValue to retry with");
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    [Category("MessageTextSubject")]
    public async Task SkippedSites_BeyondCap_ListsCapAndCountsRemainder()
    {
        SetFiles(
            ("Saver.cs", "public class Saver { public int Save(int id, string name) => id; }"),
            ("Refs.cs", """
                public class Refs
                {
                    public void Go(Saver s)
                    {
                        System.Func<int, string, int> f1 = s.Save;
                        System.Func<int, string, int> f2 = s.Save;
                        System.Func<int, string, int> f3 = s.Save;
                        System.Func<int, string, int> f4 = s.Save;
                        System.Func<int, string, int> f5 = s.Save;
                        System.Func<int, string, int> f6 = s.Save;
                        System.Func<int, string, int> f7 = s.Save;
                    }
                }
                """));

        var refusal = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(() => _changeSignatureEngine.ChangeSignatureAsync(
            "Saver.cs",
            "Save",
            new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) },
            oldSignature: ChangeSignatureOldSignature.remove));

        Assert.That(refusal!.StructuredDetail!.Cast<RoslynSentinel.Engines.Core.Navigation.SkippedCallSite>().Count(), Is.EqualTo(7), "Every method-group reference is a skipped site");
        Assert.That(refusal.Message, Does.Contain($"and {7 - ChangeSignatureEngine.MaxListedSkippedSites} more."), "The message lists the cap and counts the remainder");
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task Result_DeclaringFileIsFirstEntry()
    {
        SetFiles(
            ("Saver.cs", "public class Saver { public int Save(int id, string name) => id; }"),
            ("Caller1.cs", "public class Caller1 { public int Run(Saver s) => s.Save(1, \"a\"); }"),
            ("Caller2.cs", "public class Caller2 { public int Run(Saver s) => s.Save(2, \"b\"); }"));

        var result = await _changeSignatureEngine.ChangeSignatureAsync(
            "Saver.cs",
            "Save",
            new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) },
            oldSignature: ChangeSignatureOldSignature.remove);

        Assert.That(result.Changes.Count, Is.EqualTo(3), "The declaring file and the two caller files are changed");
        Assert.That(Path.GetFileName(result.Changes.Keys.First().ToString()), Is.EqualTo("Saver.cs"), "The declaring file is the first entry");
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task WrapperWouldBindToExistingOverload_IsRefused()
    {
        // Best effort: signatureEntry picks Set(int) because Set is overloaded; without it the name is ambiguous.
        SetFiles(("C.cs", "public class C\n{\n    public void Set(int a) {}\n    public void Set(int a, string s) {}\n}"));

        // A wrapper whose call would bind to the existing overload is refused.
        var refusal = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(() => _changeSignatureEngine.ChangeSignatureAsync(
            "C.cs",
            "Set",
            new SignatureParameterSpec[] { new ExistingParameterSpec(0), new NewParameterSpec("o", "object", "\"x\"") },
            oldSignature: ChangeSignatureOldSignature.keepAsDeprecatedWrapper,
            signatureEntry: "Set(int)"));

        Assert.That(refusal!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single().Set["oldSignature"], Is.EqualTo("remove"));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task UnknownMethod_ThrowsNotFound()
    {
        SetFiles(("C.cs", "public class C { public void Set(int a) {} }"));

        var refusal = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.NotFoundException>(() =>
            _changeSignatureEngine.ChangeSignatureAsync("C.cs", "Missing", new SignatureParameterSpec[] { new ExistingParameterSpec(0) }));

        Assert.That(refusal!.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ResultContract.FailureCode.NotFound));
        Assert.That(refusal.MissingTargetName, Is.EqualTo("Missing"));
        Assert.That(refusal.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.DeclarationNotFoundHint>(), Is.Not.Empty);
    }
}
