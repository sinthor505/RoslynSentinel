using RoslynSentinel.Common;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

// In-memory (FakeWorkspaceManager) Member(replace) tests for the container rules: a named container must hold the
// declaration, no implementation-over-interface preference, and no crossing between an enum member and a class member.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberTargetToolTests
{
    private const string FileName = "Target.cs";

    private static readonly string InterfaceAndImplementation = Crlf("""
        namespace TestProj;

        public interface IRunner
        {
            void Run();
        }

        public class Runner : IRunner
        {
            public void Run() { }
        }
        """);

    private static readonly string EnumAndClass = Crlf("""
        namespace TestProj;

        public enum Mode { Name, Other }

        public class Holder
        {
            public void Name() { }
        }
        """);

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_WrongContainer_IsNotFoundAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.replace, containerName: "Mode", memberName: "Run", newMemberSource: "public void Run(int x) { }");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(result.ErrorData.StructuredDetail, Is.Not.Null.And.Not.Empty);
        Assert.That(result.ErrorData.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_InterfaceAndImplementation_NoContainer_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.replace, memberName: "Run", newMemberSource: "public void Run(int x) { }");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(result.ErrorData.StructuredDetail, Is.Not.Null);
        Assert.That(result.ErrorData.StructuredDetail!.Count, Is.EqualTo(2));
        Assert.That(result.ErrorData.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_ContainerNamesTheInterface_EditsTheInterfaceMember()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.replace, containerName: "IRunner", memberName: "Run", newMemberSource: "[System.Obsolete(\"Edited\")] void Run();");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var text = workspace.ReadText(FileName);
        Assert.That(text, Does.Contain("[System.Obsolete(\"Edited\")]"));
        Assert.That(text.IndexOf("Edited", StringComparison.Ordinal), Is.LessThan(text.IndexOf("class Runner", StringComparison.Ordinal)), "The edit is in the interface.");
        Assert.That(text, Does.Contain("public void Run() { }"), "The implementation is left alone.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_EnumAndClassMemberSameName_NoContainer_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, EnumAndClass));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.replace, memberName: "Name", newMemberSource: "public void Name(int x) { }");
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(result.ErrorData.StructuredDetail, Is.Not.Null);
        Assert.That(result.ErrorData.StructuredDetail!.Count, Is.EqualTo(2));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(EnumAndClass));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_ClassContainer_LeavesTheEnumMember()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, EnumAndClass));
        var tools = Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.replace, containerName: "Holder", memberName: "Name", newMemberSource: "public void Name(int x) { }");
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.ErrorCode}");
        var text = workspace.ReadText(FileName);
        Assert.That(text, Does.Contain("public void Name(int x) { }"));
        Assert.That(text, Does.Contain("public enum Mode { Name, Other }"));
    }
}
