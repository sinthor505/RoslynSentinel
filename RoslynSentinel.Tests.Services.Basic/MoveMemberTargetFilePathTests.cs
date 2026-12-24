using System.IO;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// targetFilePath names a file that holds no class named targetClassName. Only the path a new class would get (the source folder
// plus <targetClassName>.cs) may stand in for "create the class"; any other miss is refused with nothing written.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberTargetFilePathTests
{
    private const string SourceStatic = "public class Source\r\n{\r\n    public static int Price(int qty) => qty;\r\n}\r\n";
    private const string TargetDeclared = "public class Target\r\n{\r\n    public int Value;\r\n}\r\n";

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_TargetFilePathMisspelt_ClassDeclaredElsewhere_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", SourceStatic), ("Target.cs", TargetDeclared));
        var targetBefore = workspace.ReadText("Target.cs");
        var sourceBefore = workspace.ReadText("Source.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Price"], targetClassName: "Target", targetFilePath: workspace.PathOf("Targets.cs")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Target.cs"), Is.EqualTo(targetBefore), "Target.cs must be unchanged after a refused move.");
            Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceBefore), "Source.cs must be unchanged after a refused move.");
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Targets.cs")).IsEmpty, Is.True, "No file may be created at the misspelt path.");
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_TargetFilePathRightNameOtherFolder_ClassDeclaredNowhere_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", SourceStatic));
        var sourceBefore = workspace.ReadText("Source.cs");
        var subTargetPath = workspace.PathOf(Path.Combine("Sub", "Target.cs"));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Price"], targetClassName: "Target", targetFilePath: subTargetPath));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceBefore), "Source.cs must be unchanged after a refused move.");
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(subTargetPath).IsEmpty, Is.True, "No file may be created in the other folder.");
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_TargetFilePathIsNewClassPath_ClassDeclaredNowhere_CreatesClass()
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", SourceStatic));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Price"], targetClassName: "Target", targetFilePath: workspace.PathOf("Target.cs")));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.False);
            Assert.That(workspace.ReadText("Target.cs"), Does.Contain("class Target"), "The new file must declare Target.");
        }
    }
}
