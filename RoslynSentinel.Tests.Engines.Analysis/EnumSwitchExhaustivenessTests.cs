using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

// ════════════════════════════════════════════════════════════════════════════
// 9. EnumSwitchExhaustiveness -> missing enum members without default case
// ════════════════════════════════════════════════════════════════════════════
[TestFixture]
[Category("ControlFlowEngine")] // sentinel:auto-category
public class EnumSwitchExhaustivenessTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private ControlFlowEngine _engine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = TestEngines.ControlFlowEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source) => _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", source)]));
    [Test]
    [Category("EnumSwitchGap")] // sentinel:auto-category
    public async Task Flags_Switch_MissingEnumMember()
    {
        SetSource(@"
public enum Status { Active, Inactive, Pending }
public class C {
    public void M(Status s) {
        switch (s) {
            case Status.Active: break;
            case Status.Inactive: break;
        }
    }
}");
        var gaps = await _engine.ScanNonExhaustiveEnumSwitchesAsync("Test.cs");
        Assert.That(gaps, Is.Not.Empty, "switch missing Pending member should be flagged");
        Assert.That(gaps[0].MissingMembers, Contains.Item("Pending"));
    }

    [Test]
    public async Task DoesNotFlag_Switch_WithDefaultCase()
    {
        SetSource(@"
public enum Status { Active, Inactive, Pending }
public class C {
    public void M(Status s) {
        switch (s) {
            case Status.Active: break;
            default: break;
        }
    }
}");
        var gaps = await _engine.ScanNonExhaustiveEnumSwitchesAsync("Test.cs");
        Assert.That(gaps, Is.Empty, "switch with default case should not be flagged - explicitly handles unknowns");
    }

    [Test]
    public async Task DoesNotFlag_Switch_AllMembersHandled()
    {
        SetSource(@"
public enum Status { Active, Inactive }
public class C {
    public void M(Status s) {
        switch (s) {
            case Status.Active: break;
            case Status.Inactive: break;
        }
    }
}");
        var gaps = await _engine.ScanNonExhaustiveEnumSwitchesAsync("Test.cs");
        Assert.That(gaps, Is.Empty, "switch covering all members must not be flagged");
    }

    [Test]
    public async Task DoesNotFlag_Switch_OnNonEnumType()
    {
        SetSource(@"
public class C {
    public void M(int x) {
        switch (x) {
            case 1: break;
            case 2: break;
        }
    }
}");
        var gaps = await _engine.ScanNonExhaustiveEnumSwitchesAsync("Test.cs");
        Assert.That(gaps, Is.Empty, "switch on non-enum type must not be flagged");
    }
}
