using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>
/// A member-not-found error from the shared member read (ReadFile with memberName, Member view) states what was searched,
/// lists the file's own members by kind with a similar name first, says when the name is declared in another file, and
/// names the next call. Driven by a run where ReadFile(memberName: CalculateDiscountedTotal) was asked before the method
/// was renamed from CalcDisc and got only "Member 'CalculateDiscountedTotal' not found".
/// </summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class MemberNotFoundDetailTests
{
    private IWorkspaceManager _workspaceManager;
    private SymbolNavigationEngine _symbolNavigationEngine;

    private const string CalcSource = """
        public class OrderPricingCalculator
        {
            private int _unrelatedField;
            public decimal CalcDisc(decimal x) => x;
            public string DescribeOrder() => "";
            public string SummarizeShipping() => "";
        }
        """;

    private const string OtherSource = """
        public class Helper
        {
            public decimal CalculateDiscountedTotal(decimal x) => x;
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Calc.cs", CalcSource), ("Other.cs", OtherSource)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private async Task<NotFoundException> ThrownForMissingAsync(string memberName, string? containerName = null)
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _symbolNavigationEngine.GetMemberSourceAsync("Calc.cs", memberName, containerName, null, null, null));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Member));
        return ex;
    }

    private static string FileNameOf(ReadTargetHint hint) => Path.GetFileName(hint.FilePath);

    [Test]
    public async Task MissingMemberWithASimilarOne_ListsMembersByKind_SimilarFirst_AndNamesTheNextCallAsync()
    {
        var ex = await ThrownForMissingAsync("CalculateDiscountedTotal2");

        // TODO: SIGNAL-GAP: MemberNotFoundDetail.cs (DescribeAsync) - the member listing by kind has no fact or candidate row.
        Assert.That(ex.Message, Does.Contain("methods: CalcDisc, DescribeOrder, SummarizeShipping"));
        Assert.That(ex.Message, Does.Contain("fields: _unrelatedField"));

        // Only the similar member is a read target; no whole-file read is added while a close name exists.
        var reads = ex.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(reads.Select(r => r.MemberName), Is.EqualTo(new[] { "CalcDisc" }));
        Assert.That(FileNameOf(reads[0]), Is.EqualTo("Calc.cs"));
        Assert.That(reads[0].ContainerName, Is.Null);
    }

    [Test]
    public async Task MissingMemberWithASimilarOne_PrefillsAReadCallForTheCandidateAsync()
    {
        var ex = await ThrownForMissingAsync("CalcDisk");

        var reads = ex.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(reads, Has.Count.EqualTo(1));
        Assert.That(reads[0].MemberName, Is.EqualTo("CalcDisc"));
        Assert.That(reads[0].ContainerName, Is.Null, "no containerName was given, so the read target omits it");

        var withContainer = await ThrownForMissingAsync("CalcDisk", "OrderPricingCalculator");

        var withReads = withContainer.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(withReads, Has.Count.EqualTo(1));
        Assert.That(withReads[0].MemberName, Is.EqualTo("CalcDisc"));
        Assert.That(withReads[0].ContainerName, Is.EqualTo("OrderPricingCalculator"));
    }

    [Test]
    public async Task ClosestMembers_ReportReadTargets()
    {
        var ex = await ThrownForMissingAsync("CalcDisk");

        // The one close member is a member-level read target: no line range, and no whole-file fallback.
        var reads = ex.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(reads.Select(r => (r.MemberName, r.StartLine, r.EndLine)), Is.EqualTo(new[] { ("CalcDisc", (int?)null, (int?)null) }));
        Assert.That(FileNameOf(reads[0]), Is.EqualTo("Calc.cs"));
    }

    [Test]
    public async Task MissingMemberDeclaredInAnotherFile_SaysWhichFileAsync()
    {
        // Other.cs declares Helper.CalculateDiscountedTotal; Calc.cs does not.
        var ex = await ThrownForMissingAsync("CalculateDiscountedTotal");

        var reads = ex.Facts.OfType<ReadTargetHint>().Where(r => r.MemberName == "CalculateDiscountedTotal").ToList();
        Assert.That(reads, Has.Count.EqualTo(1));
        Assert.That(FileNameOf(reads[0]), Is.EqualTo("Other.cs"));
        Assert.That(reads[0].ContainerName, Is.Null);

        // TODO: SIGNAL-GAP: MemberNotFoundDetail.cs (DescribeAsync, other-file hint) - the declaring type "Helper" is text only; the ReadTargetHint carries no ContainerName.
        Assert.That(ex.Message, Does.Contain("(method of Helper)"));
    }

    [Test]
    public async Task MissingMemberWithNoSimilarName_SaysNoMemberIsSimilarAndStatesItDoesNotExistAsync()
    {
        var ex = await ThrownForMissingAsync("ZzzNothingLikeThisExists");

        // No member is close, so the only read target is the whole file, and the declaration miss says no name is similar.
        var reads = ex.Facts.OfType<ReadTargetHint>().ToList();
        Assert.That(reads, Has.Count.EqualTo(1));
        Assert.That(reads[0].MemberName, Is.Null);
        Assert.That(reads[0].StartLine, Is.Null);
        Assert.That(FileNameOf(reads[0]), Is.EqualTo("Calc.cs"));
        Assert.That(ex.Facts, Does.Contain(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, reads[0].FilePath)));
        Assert.That(ex.Facts.OfType<RetryTargetHint>(), Is.Empty);
    }

    [Test]
    public async Task RightContainerMissingMember_ListsOnlyThatTypesMembersAsync()
    {
        var ex = await ThrownForMissingAsync("NoSuchMember", "OrderPricingCalculator");

        // TODO: SIGNAL-GAP: MemberNotFoundDetail.cs (DescribeAsync) - the per-type member listing has no fact or candidate row.
        Assert.That(ex.Message, Does.Contain("Members declared in type 'OrderPricingCalculator' of 'Calc.cs'"));

        // The container exists, so no container retry and no type-missing fact is offered.
        Assert.That(ex.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(ex.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key).Distinct(), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
    }

    [Test]
    public async Task WrongContainerName_KeepsTheContainerMissTextAndAddsTheMemberListAsync()
    {
        var ex = await ThrownForMissingAsync("NoSuchMember", "Missing");

        // TODO: SIGNAL-GAP: SyntaxTargetMessages.cs (DescribeContainerNotFoundCore) - the list of declared type names has no fact or candidate row.
        Assert.That(ex.Message, Does.Contain("Type 'Missing' is not declared in this file (types declared here: OrderPricingCalculator)"));

        // 'Missing' is similar to no declared type, so there is no retry; the file is the read target and the outline is the hint.
        Assert.That(ex.Facts.OfType<RetryTargetHint>(), Is.Empty);
        Assert.That(ex.Facts.OfType<ReadTargetHint>().Any(r => r.MemberName is null && r.StartLine is null && FileNameOf(r) == "Calc.cs"), Is.True);
        Assert.That(ex.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Does.Contain(DeclarationNotFoundHintKey.NoSimilarName));
    }
}
