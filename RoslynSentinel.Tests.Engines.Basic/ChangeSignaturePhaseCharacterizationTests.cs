using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Characterization of ChangeSignatureEngine.ChangeSignatureAsync ahead of the phase extraction in plan_change_signature_phase_extraction.md:
/// a new parameter without a default, the skipped-site cap, the order of the changed files, and two best-effort cases. Each asserts the
/// outcome and structured fields (Error, Changes, SkippedCallSites); the refusal wording is asserted only for the cap remainder.
/// </summary>
[TestFixture]
public class ChangeSignaturePhaseCharacterizationTests
{
    // Equal to ChangeSignatureEngine.MaxListedSkippedSites (5). Step 8 replaces this local with the constant.
    private const int Cap = 5;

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

        var result = await _changeSignatureEngine.ChangeSignatureAsync(
            "Pair.cs",
            "Set",
            new SignatureParameterSpec[] { new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("c", "int", "") });

        Assert.That(result.Error, Is.Not.Null, "A new parameter without a default is refused when the old signature is not kept");
        Assert.That(result.Changes, Is.Empty, "A refused change writes nothing");
        Assert.That(result.SkippedCallSites, Is.Empty, "The refusal is decided before any call site is planned");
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

        var result = await _changeSignatureEngine.ChangeSignatureAsync(
            "Saver.cs",
            "Save",
            new SignatureParameterSpec[] { new ExistingParameterSpec(1), new ExistingParameterSpec(0) },
            oldSignature: ChangeSignatureOldSignature.remove);

        Assert.That(result.SkippedCallSites.Count, Is.EqualTo(7), "Every method-group reference is a skipped site");
        Assert.That(result.Changes, Is.Empty, "A refused change writes nothing");
        Assert.That(result.Error, Is.Not.Null, "Skipped sites refuse the remove");
        Assert.That(result.Error, Does.Contain($"and {7 - Cap} more."), "The message lists the cap and counts the remainder");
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

        Assert.That(result.Error, Is.Null);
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

        var result = await _changeSignatureEngine.ChangeSignatureAsync(
            "C.cs",
            "Set",
            new SignatureParameterSpec[] { new ExistingParameterSpec(0), new NewParameterSpec("o", "object", "\"x\"") },
            oldSignature: ChangeSignatureOldSignature.keepAsDeprecatedWrapper,
            signatureEntry: "Set(int)");

        Assert.That(result.Error, Is.Not.Null, "A wrapper whose call would bind to the existing overload is refused");
        Assert.That(result.Changes, Is.Empty, "A refused change writes nothing");
    }
}
