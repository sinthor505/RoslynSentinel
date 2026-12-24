using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")]
public sealed class MemberRemoveSetTests
{
    private const string FileName = "Helper.cs";

    private static readonly string MutualSource = Crlf("""
        namespace TestProj;

        public class Helper
        {
            /// <summary>See <see cref="Pong"/>.</summary>
            public void Ping(int n) { if (n > 0) Pong(n - 1); }

            /// <summary>See <see cref="Ping"/>.</summary>
            public void Pong(int n) { if (n > 0) Ping(n - 1); }

            public void Keep() { }
        }
        """);

    private static async Task AssertCompilesAsync(InMemoryWorkspace workspace)
    {
        foreach (var project in workspace.Manager.CurrentSolution!.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        }
    }

    [Test]
    public async Task RemoveSet_MutualReferencesAndCrefs_RemovesBoth()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, MutualSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.remove, containerName: "Helper", memberNames: ["Ping", "Pong"], autoStage: true));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText(FileName);
        Assert.That(text, Does.Not.Contain("Ping"));
        Assert.That(text, Does.Not.Contain("Pong"));
        Assert.That(text, Does.Contain("public void Keep()"));
        await AssertCompilesAsync(workspace);
    }

    [Test]
    public async Task RemoveSet_UsedFromOutsideTheSet_RefusesAndWritesNothing()
    {
        var source = MutualSource.Replace("public void Keep() { }", "public void Keep() { Ping(1); }", StringComparison.Ordinal);
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.remove, containerName: "Helper", memberNames: ["Ping", "Pong"], autoStage: true));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var blockers = result.ErrorData!.StructuredDetail!.OfType<MemberRemovalBlocker>().ToList();
        Assert.That(blockers.Select(b => $"{b.MemberName}:{b.Cause}"), Is.EqualTo(new[] { "Ping:Referenced" }));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    public async Task RemoveSet_UnknownName_RefusesAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, MutualSource));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.remove, containerName: "Helper", memberNames: ["Ping", "Pong", "Missing"], autoStage: true));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var blockers = result.ErrorData!.StructuredDetail!.OfType<MemberRemovalBlocker>().ToList();
        Assert.That(blockers.Select(b => $"{b.MemberName}:{b.Cause}"), Is.EqualTo(new[] { "Missing:NotFound" }));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    public async Task RemoveSet_WithMemberNameToo_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, MutualSource));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.remove, memberName: "Keep", memberNames: ["Ping"], autoStage: true));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    private static string SharedSource(string parameterType) => Crlf($$"""
        namespace TestProj;

        public static class Shared
        {
            public static int Twice({{parameterType}} x) => (int)x * 2;
        }
        """);

    private static string ConsumerSource(string header, string useDoc = "Uses the helper.") => Crlf($$"""
        {{header}}
        namespace TestProj;

        public class Consumer
        {
            /// <summary>{{useDoc}}</summary>
            public int Use() => Twice(2);

            private static int Twice(int x) => x * 2;
        }
        """);

    [Test]
    public async Task RemoveStaticWithUsingStaticTwin_FollowingBothOfferedCalls_RemovesTheCopyAndCompiles()
    {
        using var workspace = InMemoryWorkspace.Create(("Shared.cs", SharedSource("int")), ("Consumer.cs", ConsumerSource("using static TestProj.Shared;")));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var refused = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Consumer.cs"), operation: MemberAction.remove, containerName: "Consumer", memberName: "Twice", autoStage: true));

        Assert.That(refused.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var offer = refused.ErrorData!.StructuredDetail!.OfType<SharedMethodRemovalOffer>().ExactlyOne();
        Assert.That(offer.Symbol, Is.EqualTo("M:TestProj.Consumer.Twice(System.Int32)"));
        Assert.That(offer.Factory, Is.EqualTo("M:TestProj.Shared.Twice(System.Int32)"));
        var route = refused.ErrorData.Facts.OfType<RoslynSentinel.Services.Basic.Refactoring.SharedMethodRemovalHint>().ExactlyOne();
        Assert.That((route.Symbol, route.Factory), Is.EqualTo((offer.Symbol, offer.Factory)));

        var semantic = new SemanticFindReplaceService(
            new SemanticReplaceEngine(workspace.Manager),
            Support.Basic.TestEngines.ValidationEngine(workspace.Manager),
            workspace.Manager,
            NullLogger<SemanticFindReplaceService>.Instance,
            new ValidateAndApplyService(null));
        var redirected = await TestCall.Run(() => semantic.SemanticFindReplaceTool(reason: new ToolCallReason("following the offered call"), operation: SemanticReplaceOperation.replaceInvocation,
            symbol: offer.Symbol, mode: SemanticReplaceMode.apply, factory: offer.Factory));
        Assert.That(redirected.IsError, Is.False, $"error: {redirected.ErrorData?.Message}");

        var removed = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Consumer.cs"), operation: MemberAction.remove, containerName: "Consumer", memberName: "Twice", autoStage: true));

        Assert.That(removed.IsError, Is.False, $"error: {removed.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Consumer.cs"), Does.Not.Contain("private static int Twice"));
        await AssertCompilesAsync(workspace);
    }

    // No using static import; a shared method with another signature; a doc cref that replaceInvocation would leave.
    [TestCase("", "int", "Uses the helper.")]
    [TestCase("using static TestProj.Shared;", "long", "Uses the helper.")]
    [TestCase("using static TestProj.Shared;", "int", "Uses <see cref=\"Twice(int)\"/>.")]
    public async Task RemoveStaticWithCallers_NoWorkingRoute_OffersNothing(string header, string parameterType, string useDoc)
    {
        using var workspace = InMemoryWorkspace.Create(("Shared.cs", SharedSource(parameterType)), ("Consumer.cs", ConsumerSource(header, useDoc)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var refused = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Consumer.cs"), operation: MemberAction.remove, containerName: "Consumer", memberName: "Twice", autoStage: true));

        Assert.That(refused.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(refused.ErrorData!.StructuredDetail, Is.Null);
    }
}
