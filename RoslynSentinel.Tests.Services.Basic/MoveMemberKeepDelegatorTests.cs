using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveMember keepDelegator coverage moved from Tests.Tools.Advanced (BatteryTwentyFourTests, DryRunLineChangesTests) during the core split. In-memory (InMemoryWorkspace).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberKeepDelegatorTests
{
    private static void AssertPlausibleDryRunLineChanges(AppliedChangeSummary summary)
    {
        Assert.That(summary.DryRun, Is.True, "The summary must be flagged as a dry run.");
        Assert.That(summary.LineChanges, Is.Not.Null.And.Not.Empty, "A dry run must fill LineChanges.");
        Assert.That(summary.LineChanges!.Sum(change => change.LinesAdded), Is.GreaterThan(0), "LinesAdded must count the preview's added lines.");
        Assert.That(summary.LineChanges!.Sum(change => change.LinesRemoved), Is.GreaterThan(0), "LinesRemoved must count the preview's removed lines.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_StaticToExistingClass_NoEolOrCollateralRefusal()
    {
        const string original = "public class Src\r\n{\r\n    public static int Foo(int x) { return x + 1; }\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(text, Does.Contain("public static int Foo(int x) => global::Target.Foo(x);"), "The forwarder is written.");
        Assert.That(text, Does.Not.Match("(?<!\r)\n"), "The forwarder must keep the file's CRLF line endings.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_MixedInstanceAndStatic_StaticForwarderIsTypeQualified()
    {
        const string original = "public class Source\r\n{\r\n    private readonly Target _target = new Target();\r\n\r\n    public int Run(int x) => Helper(x) + 1;\r\n\r\n    internal static int Helper(int x) => x * 2;\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Run", "Helper"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(text, Does.Contain("this._target.Run(x)"), "The instance forwarder goes through the source field.");
        Assert.That(text, Does.Contain("global::Target.Helper(x)"), "The static forwarder is type-qualified, not called through the instance receiver.");
        Assert.That(text, Does.Not.Contain("this._target.Helper"), "A static forwarder must not use the instance receiver.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_ListedPrivateHelper_MovesWithoutForwarderAndCompiles()
    {
        const string original = "public class Source\r\n{\r\n    private readonly Target _target = new Target();\r\n\r\n    public int Run(int x) => Helper(x) + 1;\r\n\r\n    private int Helper(int x) => x * 2;\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Run", "Helper"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        // A successful write has passed the compile check, so no error also means the result compiles.
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        var source = text[..text.IndexOf("class Target", StringComparison.Ordinal)];
        var target = text[text.IndexOf("class Target", StringComparison.Ordinal)..];
        Assert.That(source, Does.Contain("this._target.Run(x)"), "The public member keeps a forwarder.");
        Assert.That(source, Does.Not.Contain("Helper"), "The private helper leaves no forwarder behind.");
        Assert.That(target, Does.Contain("private int Helper(int x) => x * 2;"), "The helper arrives in the target still private.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_PrivateHelperUsedByStayingMember_RefusedAndNothingWritten()
    {
        const string original = "public class Source\r\n{\r\n    private readonly Target _target = new Target();\r\n\r\n    public int Run(int x) => Helper(x) + 1;\r\n\r\n    public int Stays(int x) => Helper(x);\r\n\r\n    private int Helper(int x) => x * 2;\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Run", "Helper"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_DryRun_FillsLineChangesAndWritesNothing()
    {
        var original = "public class Src\n{\n    public static int Foo(int x) { return x + 1; }\n}\n\npublic class Target\n{\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original.ReplaceLineEndings("\r\n")));
        var before = workspace.ReadText("Refactor.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["Foo"], targetClassName: "Target", dryRun: true, oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        AssertPlausibleDryRunLineChanges(result.SuccessData!);
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A dry run must not write the file.");
    }
}
