using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Suspected data loss: MoveMember to a target class that does not exist, where a file named after that class already sits in the
// source folder. The engine would create Helper.cs next to the source, overwriting the existing file. Expected: refused, nothing written.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberExistingFileTests
{
    private const string SourceStatic = "public class Source\r\n{\r\n    public static int Price(int qty) => qty;\r\n}\r\n";
    private const string SourceInstance = "public class Source\r\n{\r\n    public int Double(int qty) => qty * 2;\r\n}\r\n";
    private const string HelperUnrelated = "public class Unrelated\r\n{\r\n    public int Value;\r\n}\r\n";

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_StaticMemberToNewClass_ExistingFileWithThatName_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", SourceStatic), ("Helper.cs", HelperUnrelated));
        var helperBefore = workspace.ReadText("Helper.cs");
        var sourceBefore = workspace.ReadText("Source.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Price"], targetClassName: "Helper"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Helper.cs"), Is.EqualTo(helperBefore), "Helper.cs must be unchanged after a refused move.");
            Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceBefore), "Source.cs must be unchanged after a refused move.");
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_InstanceMemberToNewClass_ExistingFileWithThatName_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", SourceInstance), ("Helper.cs", HelperUnrelated));
        var helperBefore = workspace.ReadText("Helper.cs");
        var sourceBefore = workspace.ReadText("Source.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Double"], targetClassName: "Helper"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Helper.cs"), Is.EqualTo(helperBefore), "Helper.cs must be unchanged after a refused move.");
            Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceBefore), "Source.cs must be unchanged after a refused move.");
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        }
    }
}
