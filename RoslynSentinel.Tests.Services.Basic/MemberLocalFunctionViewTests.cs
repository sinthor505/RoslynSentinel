// Tool-layer coverage for Member(view) on a local function: a unique local function is returned with its
// note, a same-named method or class wins over it (with a retry hint), and two local functions need
// containerName to pick one.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("RefactoringStructuralImpl")]
public class MemberLocalFunctionViewTests
{
    private const string FileName = "MemberLocalFunctionView.cs";

    private const string UniqueSource = "public class Holder\n{\n    public void Run()\n    {\n        void Helper(int x)\n        {\n        }\n        Helper(1);\n    }\n}";

    private const string MethodAndLocalSource = "public class Holder\n{\n    public void Helper() { }\n    public void Run()\n    {\n        void Helper() { }\n        Helper();\n    }\n}";

    private const string ClassAndLocalSource = "public class Helper\n{\n}\npublic class Holder\n{\n    public void Run()\n    {\n        void Helper() { }\n    }\n}";

    private const string TwoLocalsSource = "public class Holder\n{\n    public void A()\n    {\n        void Helper() { }\n    }\n    public void B()\n    {\n        void Helper() { }\n    }\n}";

    private IWorkspaceManager _workspaceManager = null!;
    private RefactoringStructuralService _impl = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _impl = TestTools.Create<RefactoringStructuralService>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    [Test]
    public async Task Member_View_UniqueLocalFunction_ReturnsSourceWithNote()
    {
        LoadSource(UniqueSource);

        var result = await TestCall.Run(() => _impl.Member(
            reason: "local function view test: unique local function Helper",
            filePath: FileName,
            operation: MemberAction.view,
            memberName: "Helper"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var member = ((MemberSourceViewResult)result.SuccessData!).Member;
        Assert.That(member.Kind, Is.EqualTo("localFunction"));
        Assert.That(member.Source, Does.Contain("void Helper(int x)"));
        Assert.That(((MemberSourceViewResult)result.SuccessData!).OtherData, Has.Count.EqualTo(1));
        Assert.That(((MemberSourceViewResult)result.SuccessData!).OtherData![0].Source, Is.EqualTo("MemberSource"));
    }

    [Test]
    public async Task Member_View_MethodAndLocalFunctionSameName_MethodWinsWithRetryHint()
    {
        LoadSource(MethodAndLocalSource);

        var result = await TestCall.Run(() => _impl.Member(
            reason: "local function view test: method Helper shadows local function Helper",
            filePath: FileName,
            operation: MemberAction.view,
            memberName: "Helper"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var member = ((MemberSourceViewResult)result.SuccessData!).Member;
        Assert.That(member.Kind, Is.EqualTo("method"));
        Assert.That(member.Source, Does.Contain("public void Helper()"));
        Assert.That(((MemberSourceViewResult)result.SuccessData!).OtherData, Has.Count.EqualTo(1));
        Assert.That(((MemberSourceViewResult)result.SuccessData!).OtherData![0].Source, Is.EqualTo("MemberSource"));
    }

    [Test]
    public async Task Member_View_ClassAndLocalFunctionSameName_ClassWins()
    {
        LoadSource(ClassAndLocalSource);

        var result = await TestCall.Run(() => _impl.Member(
            reason: "local function view test: class Helper shadows local function Helper",
            filePath: FileName,
            operation: MemberAction.view,
            memberName: "Helper"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var member = ((MemberSourceViewResult)result.SuccessData!).Member;
        Assert.That(member.Kind, Is.EqualTo("class"));
        Assert.That(member.Source, Does.Contain("public class Helper"));
    }

    [Test]
    public async Task Member_View_TwoLocalFunctionsSameName_AmbiguousNamesBothEnclosingMembers()
    {
        LoadSource(TwoLocalsSource);

        var ambiguous = await TestCall.Run(() => _impl.Member(
            reason: "local function view test: two local functions named Helper without containerName",
            filePath: FileName,
            operation: MemberAction.view,
            memberName: "Helper"));

        Assert.That(ambiguous.IsError, Is.True);
        Assert.That(ambiguous.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = ambiguous.ErrorData.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].Selections!.Select(s => s.ContainerName), Has.Some.EndsWith("A"));
        Assert.That(rows[1].Selections!.Select(s => s.ContainerName), Has.Some.EndsWith("B"));
    }

    [Test]
    public async Task Member_View_TwoLocalFunctionsSameName_ContainerNamePicksEnclosingMethod()
    {
        LoadSource(TwoLocalsSource);

        var result = await TestCall.Run(() => _impl.Member(
            reason: "local function view test: containerName selects the local function inside method A",
            filePath: FileName,
            operation: MemberAction.view,
            memberName: "Helper",
            containerName: "A"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var member = ((MemberSourceViewResult)result.SuccessData!).Member;
        Assert.That(member.Kind, Is.EqualTo("localFunction"));
        Assert.That(member.MemberStartLine, Is.EqualTo(5));
        Assert.That(member.Source, Does.Contain("void Helper()"));
    }

    private void LoadSource(string source)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }
}
