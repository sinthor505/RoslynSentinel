using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// Member accepts the Type.Member spelling that outlines print. In-memory (InMemoryWorkspace).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberQualifiedNameTests
{
    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Member_ReplaceQualifiedEnumMemberName_ReplacesEnumMember()
    {
        const string source = "namespace TestProj;\r\n\r\npublic enum Status\r\n{\r\n    Active,\r\n    Pending\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Status.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringStructuralService>(workspace.Manager);

        var result = await tools.Member(reason: "test message", filePath: workspace.PathOf("Status.cs"), operation: MemberAction.replace, memberName: "Status.Pending", newMemberSource: "Waiting", autoStage: true);

        Assert.That(ServiceError.IsError(result), Is.False);
        var text = workspace.ReadText("Status.cs");
        Assert.That(text, Does.Contain("Waiting"));
        Assert.That(text, Does.Not.Contain("Pending"));
        Assert.That(text, Does.Contain("Active"));
    }
}
