using RoslynSentinel.Common;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>FindReferences splits a signature written in symbolName, such as Run(int).</summary>
[TestFixture]
[Category("WorkspaceTools")]
public class SearchUsageSelectorTests
{
    private const string Source = """
        public class Holder
        {
            public void Run(int x) { }
            public void Run(string s) { }
            public void CallInt() { Run(1); }
            public void CallString() { Run("a"); }
        }
        """;

    [TestCase(FindReferencesKind.callers)]
    [TestCase(FindReferencesKind.all)]
    public async Task FindReferences_SignatureInSymbolName_SelectsOverload(FindReferencesKind kind)
    {
        using var workspace = FakeWorkspaceManager.ReadWrite();
        var service = TestTools.Create<SymbolRelationshipService>(workspace);
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("A.cs", Source)]));

        var result = await TestCall.Run(() => service.FindReferences("signature split test", "Run(int)", kind));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var callers = result.SuccessData is ReferencesSearchResult references
            ? references.Callers
            : ((CallersSearchResult)result.SuccessData!).Callers;
        Assert.That(callers.Select(c => c.CallerMethod), Is.EqualTo(new[] { "CallInt" }));
    }
}
