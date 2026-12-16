using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Tests;

/// <summary>
/// Slice E step 1 of proposal_not_found_cause_from_prior_tool_call: <see cref="SpeculativeAdvice.Resolve"/> is the identity
/// function, and the not-found builders that route their hedge sentence through it render byte-identical text. The tail
/// assertions pin the exact hedge sentences, so a builder that rewords one fails here.
/// </summary>
[TestFixture]
[Category("MessageTextSubject")] // the shared message builder's wording is the subject under test (ratchet exemption)
[Category("WorkspaceTools")] // sentinel:auto-category
public class SpeculativeAdviceTests
{
    private static readonly string MissingPath = Path.Combine(Path.GetTempPath(), "no-such-dir-xyz", "OrderPricingCalculater.cs");

    [TestCase("")]
    [TestCase("A file read earlier under this name may since have been renamed or moved.")]
    [TestCase("If none of these is the symbol you meant, it does not exist in this solution.")]
    [TestCase("first line\nsecond line\r\nthird line")]
    [TestCase("  leading and trailing space  ")]
    public void Resolve_WithNoContext_ReturnsTheHedgeUnchanged(string hedge)
    {
        ToolCallContext.Set(null);

        Assert.That(SpeculativeAdvice.Resolve(hedge), Is.EqualTo(hedge));
    }

    private const string Hedge = "A file read earlier under this name may since have been renamed or moved.";

    [TearDown]
    public void ResetContext()
    {
        ToolCallContext.Set(null);
    }

    // Records the given effects as one writer call (session writerSession) and attaches a lookup context for term (session lookupSession).
    private static void AttachLookup(string term, string? lookupSession, string? writerSession, Action<ToolCallContext>? record, bool withIndex = true)
    {
        var index = new EditEffectIndex();
        var writer = new ToolCallContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = writerSession };
        writer.AssignToolCallId("a76e9f1c");
        record?.Invoke(writer);
        writer.CommitPendingEffects(index);
        ToolCallContext.Set(new ToolCallContext("agent-1", null, "LocateSymbol", "look", 0)
        {
            SessionId = lookupSession,
            MissingTerm = term,
            EditEffects = withIndex ? index : null,
        });
    }

    private static void RecordRename(ToolCallContext writer)
    {
        writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.Bar", "M:N.Foo.Bar", "Bar", "Baz", null, "Foo.cs");
    }

    [Test]
    public void Resolve_WithARecordedRename_ReturnsTheFactInPlaceOfTheHedge()
    {
        AttachLookup("Bar", "s1", "s1", RecordRename);

        var text = SpeculativeAdvice.Resolve(Hedge);

        Assert.That(text, Is.Not.EqualTo(Hedge));
        Assert.That(text, Does.StartWith("Call `a76e9f1c` (`RenameSymbol`, this agent, "));
        Assert.That(text, Does.EndWith(" ago) renamed `N.Foo.Bar` to `N.Foo.Baz`."));
        Assert.That(text, Does.Not.StartWith("`Bar` was not found"));
        Assert.That(text, Does.Not.Contain(Hedge));
    }

    [Test]
    public void Resolve_WithNoEffectForTheTerm_ReturnsTheHedge()
    {
        AttachLookup("Unrelated", "s1", "s1", RecordRename);

        Assert.That(SpeculativeAdvice.Resolve(Hedge), Is.EqualTo(Hedge));
    }

    [Test]
    public void Resolve_WithAnotherSessionsEffect_ReturnsTheHedge()
    {
        AttachLookup("Bar", "s2", "s1", RecordRename);

        Assert.That(SpeculativeAdvice.Resolve(Hedge), Is.EqualTo(Hedge));
    }

    [Test]
    public void Resolve_WhenTheNameWasDeclaredAgainAfterTheRename_ReturnsTheHedge()
    {
        AttachLookup("Bar", "s1", "s1", writer =>
        {
            RecordRename(writer);
            writer.RecordEffect(EditEffectKind.Added, "N.Foo.Bar", "M:N.Foo.Bar", "Bar", null, null, "Foo.cs");
        });

        Assert.That(SpeculativeAdvice.Resolve(Hedge), Is.EqualTo(Hedge));
    }

    [Test]
    public void Resolve_WithoutAnEffectIndexOrATerm_ReturnsTheHedge()
    {
        AttachLookup("Bar", "s1", "s1", RecordRename, withIndex: false);
        Assert.That(SpeculativeAdvice.Resolve(Hedge), Is.EqualTo(Hedge));

        ToolCallContext.Set(new ToolCallContext("agent-1", null, "LocateSymbol", "look", 0) { SessionId = "s1", EditEffects = new EditEffectIndex() });
        Assert.That(SpeculativeAdvice.Resolve(Hedge), Is.EqualTo(Hedge));
    }

    [Test]
    public void Resolve_WhenTheSolutionAccessorThrows_StillReturnsTheFact()
    {
        var index = new EditEffectIndex();
        var writer = new ToolCallContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
        RecordRename(writer);
        writer.CommitPendingEffects(index);
        ToolCallContext.Set(new ToolCallContext("agent-1", null, "LocateSymbol", "look", 0)
        {
            SessionId = "s1",
            MissingTerm = "Bar",
            EditEffects = index,
            CurrentSolution = () => throw new InvalidOperationException("workspace busy"),
        });

        Assert.That(SpeculativeAdvice.Resolve(Hedge), Does.EndWith("renamed `N.Foo.Bar` to `N.Foo.Baz`."));
    }

    [Test]
    public void FileNotFoundMessage_WithCandidates_CandidateFactCarriesThePath()
    {
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate("OrderPricingCalculator.cs", 1, false)];

        var result = FileNotFoundMessage.Compose(MissingPath, candidates, 2);

        Assert.That(result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate }));
        Assert.That(result.Facts.Cast<FileNotFoundHint>().Single().Path, Is.EqualTo("OrderPricingCalculator.cs"));
        Assert.That(result.Message, Does.Contain("OrderPricingCalculator.cs"));
    }

    [Test]
    public void FileNotFoundMessage_WithoutCandidatesAndNoListingTool_NoSimilarNameFact()
    {
        IReadOnlyList<FileCandidate> noCandidates = [];

        var result = FileNotFoundMessage.Compose(MissingPath, noCandidates, 3);

        Assert.That(result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(result.Message, Does.Contain(MissingPath));
        Assert.That(result.Message, Does.Not.Contain("ListSolutionItems"));
    }

    [Test]
    public void SymbolNotFoundDetail_WithCandidates_EndsWithTheDoesNotExistHedgeVerbatim()
    {
        IReadOnlyList<SymbolCandidate> candidates = [new SymbolCandidate("CalcDiscount", "method", "Calculator", "Calc.cs", 12, null, 1)];

        var text = SymbolNotFoundDetail.RenderCandidates("CalcDsc", "method", "the loaded solution", candidates, wholeSolution: true);

        Assert.That(text, Does.EndWith("\nRetry with the exact symbol you meant. If none of these is the symbol you meant, it does not exist in this solution."));
    }

    [Test]
    public void SymbolNotFoundDetail_WithoutCandidates_EndsWithTheDoesNotExistHedgeVerbatim()
    {
        var text = SymbolNotFoundDetail.RenderNoCandidates("Missing", "method", "the loaded solution", null, null);

        Assert.That(text, Does.EndWith(". If it is not in that list, the symbol does not exist in this solution."));
    }

    [Test]
    public void Resolve_WithARecordedRename_SetsHasEditEffectFact()
    {
        AttachLookup("Bar", "s1", "s1", RecordRename);

        SpeculativeAdvice.Resolve(Hedge);

        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }

    [Test]
    public void Resolve_WithNoFact_LeavesHasEditEffectFactFalse()
    {
        AttachLookup("Unrelated", "s1", "s1", RecordRename);

        SpeculativeAdvice.Resolve(Hedge);

        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.False);
    }

    [Test]
    public void NotFoundEvidence_ForCurrentCall_SkipsTheFindingWhenABuilderAlreadyEmbeddedTheFact()
    {
        AttachLookup("Bar", "s1", "s1", RecordRename);
        SpeculativeAdvice.Resolve(Hedge);

        var notes = NotFoundEvidence.ForCurrentCall("NotFound");

        Assert.That(notes, Is.Empty);
    }

    [Test]
    public void NotFoundEvidence_ForCurrentCall_WithoutAPriorResolve_AttachesTheFindingAndSetsTheFlag()
    {
        AttachLookup("Bar", "s1", "s1", RecordRename);

        var notes = NotFoundEvidence.ForCurrentCall("NotFound");

        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Source, Is.EqualTo("EditEffect"));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }

    // Records a DeleteFile of Common/Foo.cs by writer session writerSession and attaches a lookup context whose target path is targetPath (no MissingTerm).
    private static void AttachFileLookup(string targetPath, string? lookupSession, string? writerSession, bool withIndex = true)
    {
        var index = new EditEffectIndex();
        var writer = new ToolCallContext("agent-1", null, "DeleteFile", "delete", 0) { SessionId = writerSession };
        writer.AssignToolCallId("d41f7a02");
        writer.RecordEffect(EditEffectKind.FileDeleted, "RoslynSentinel.Common/Foo.cs", null, "Foo", null, null, "RoslynSentinel.Common/Foo.cs");
        writer.CommitPendingEffects(index);
        ToolCallContext.Set(new ToolCallContext("agent-1", null, "GetMethodSource", "look", 0)
        {
            SessionId = lookupSession,
            TargetFilePath = targetPath,
            EditEffects = withIndex ? index : null,
        });
    }

    [Test]
    public void ResolveForFile_WithARecordedFileDelete_ReturnsTheFactAndSetsTheFlag()
    {
        AttachFileLookup(@"C:\repo\RoslynSentinel.Common\Foo.cs", "s1", "s1");

        var text = SpeculativeAdvice.ResolveForFile(Hedge);

        Assert.That(text, Does.StartWith("Call `d41f7a02` (`DeleteFile`, this agent, "));
        Assert.That(text, Does.EndWith(" ago) deleted `RoslynSentinel.Common/Foo.cs`."));
        Assert.That(text, Does.Not.Contain(Hedge));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }

    [Test]
    public void ResolveForFile_WithoutAMatchingFileEffect_ReturnsTheHedgeUnchangedAndLeavesTheFlagFalse()
    {
        ToolCallContext.Set(null);
        Assert.That(SpeculativeAdvice.ResolveForFile(Hedge), Is.EqualTo(Hedge));

        AttachFileLookup(@"C:\repo\RoslynSentinel.Common\Bar.cs", "s1", "s1");
        Assert.That(SpeculativeAdvice.ResolveForFile(Hedge), Is.EqualTo(Hedge));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.False);

        AttachFileLookup(@"C:\repo\RoslynSentinel.Common\Foo.cs", "s2", "s1");
        Assert.That(SpeculativeAdvice.ResolveForFile(Hedge), Is.EqualTo(Hedge));

        AttachFileLookup(@"C:\repo\RoslynSentinel.Common\Foo.cs", "s1", "s1", withIndex: false);
        Assert.That(SpeculativeAdvice.ResolveForFile(Hedge), Is.EqualTo(Hedge));
    }

    [Test]
    public void FileNotFoundMessage_WithoutCandidates_AfterADeleteOfTheFile_KeepsNoSimilarNameFactAndEditEffectInMessage()
    {
        const string target = @"C:\repo\RoslynSentinel.Common\Foo.cs";
        AttachFileLookup(target, "s1", "s1");
        IReadOnlyList<FileCandidate> noCandidates = [];

        var result = FileNotFoundMessage.Compose(target, noCandidates, 3);

        Assert.That(result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(result.Message, Does.Contain("d41f7a02"));
        Assert.That(result.Message, Does.Contain("RoslynSentinel.Common/Foo.cs"));
        // TODO: SIGNAL-GAP: NoSimilarName carries no field saying the hedge was replaced by a recorded delete; the test keeps the text check below.
        Assert.That(result.Message, Does.Not.Contain("may since have been renamed or moved"));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }

    [Test]
    public void FileNotFoundMessage_WithCandidates_AfterADeleteOfTheFile_CandidateFactAndEditEffectInMessage()
    {
        const string target = @"C:\repo\RoslynSentinel.Common\Foo.cs";
        AttachFileLookup(target, "s1", "s1");
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate("OtherFoo.cs", 1, false)];

        var result = FileNotFoundMessage.Compose(target, candidates, 2);

        Assert.That(result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate }));
        Assert.That(result.Facts.Cast<FileNotFoundHint>().Single().Path, Is.EqualTo("OtherFoo.cs"));
        Assert.That(result.Message, Does.Contain("d41f7a02"));
        // TODO: SIGNAL-GAP: a Candidate fact does not say the "does not exist" hedge was replaced by a recorded delete; the test keeps the text check below.
        Assert.That(result.Message, Does.Not.Contain("it does not exist in this solution"));
    }

    [Test]
    public void NotFoundEvidence_ForCurrentCall_ForAFileNotFoundAfterADelete_AttachesTheFileFactWithoutAMissingTerm()
    {
        AttachFileLookup(@"RoslynSentinel.Common\Foo.cs", "s1", "s1");

        ToolCallContext.Current!.RecordMissingTarget("file");
        var notes = NotFoundEvidence.ForCurrentCall("NotFound");

        Assert.That(notes, Has.Count.EqualTo(1));
        Assert.That(notes[0].Source, Is.EqualTo("EditEffect"));
        Assert.That(notes[0].Message, Does.StartWith("`RoslynSentinel.Common\\Foo.cs` was not found. Call `d41f7a02` (`DeleteFile`, this agent, "));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }
}
