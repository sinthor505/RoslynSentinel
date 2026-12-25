using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// A view call given a bare file name reads the one loaded file with that name and reports a FileResolved finding.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ViewFileResolvedTests
{
    private const string Source = """
        namespace N;

        public class Foo
        {
            public Foo(int seed) { }

            public int Add(int a, string b) => a + b.Length;
        }
        """;

    [TestCase("Member")]
    [TestCase("UsingDirective")]
    [TestCase("SummaryComment")]
    [TestCase("MethodSignature")]
    [TestCase("ConstructorParameter")]
    public async Task View_BareFileName_CarriesFileResolved(string tool)
    {
        using var workspace = InMemoryWorkspace.Create(("Sub/Target.cs", Source.ReplaceLineEndings("\r\n")));
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");

        var result = await ViewAsync(tool, workspace);

        Assert.That(result, Is.InstanceOf<IOtherDataResult>());
        var otherData = ((IOtherDataResult)result).OtherData;
        Assert.That(otherData, Is.Not.Null);
        Assert.That(otherData!.Count(item => item.Source == OtherDataItem.Sources.FileResolved), Is.EqualTo(1));
    }

    private static Task<object> ViewAsync(string tool, InMemoryWorkspace workspace)
    {
        const string bareName = "Target.cs";
        const string reason = "bare name view test";
        return tool switch
        {
            "Member" => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringStructuralService>(workspace.Manager)
                .Member(reason: reason, filePath: bareName, operation: MemberAction.view, containerName: "Foo"),
            "UsingDirective" => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringExtractionDocsService>(workspace.Manager)
                .UsingDirective(reason: reason, filePath: bareName, operation: AddRemoveViewAction.view),
            "SummaryComment" => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringExtractionDocsService>(workspace.Manager)
                .SummaryComment(reason: reason, filePath: bareName, operation: AddRemoveViewAction.view, targetName: "Add"),
            "MethodSignature" => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringSignatureService>(workspace.Manager)
                .MethodSignature(reason: reason, filePath: bareName, operation: MethodParameterAction.view, methodName: "Add"),
            "ConstructorParameter" => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RefactoringSignatureService>(workspace.Manager)
                .ConstructorParameter(reason: reason, filePath: bareName, operation: AddRemoveViewAction.view, className: "Foo"),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
        };
    }
}
