using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
public class UnresolvedCallSiteGroupsTests
{
    private const string Fix = "Declare a field of the old type";

    private static CallSiteLedgerEntry Entry(string file, int line, CallSiteStatus status, params string[] candidates) => new()
    {
        EntryId = file + ":" + line.ToString(),
        FilePath = file,
        Line = line,
        BrokenExpression = "x.Call()",
        OldStaticType = "Old",
        Status = status,
        CandidatesInScope = candidates,
    };

    [Test]
    public void FromLedgerEntries_GroupsByFileWithReasonCounts()
    {
        var entries = new List<CallSiteLedgerEntry>
        {
            Entry("src/B.cs", 30, CallSiteStatus.Ambiguous, "zeta", "alpha", "Beta"),
            Entry("src/A.cs", 12, CallSiteStatus.NoCandidateIntroducible),
            Entry("src/C.cs", 5, CallSiteStatus.Ambiguous),
            Entry("src/B.cs", 10, CallSiteStatus.NoCandidateIntroducible, "alpha"),
            Entry("src/A.cs", 12, CallSiteStatus.NoCandidateIntroducible),
            Entry("src/B.cs", 30, CallSiteStatus.Ambiguous, "alpha"),
            Entry("src/A.cs", 4, CallSiteStatus.Ambiguous),
        };

        var groups = UnresolvedCallSiteGroups.FromLedgerEntries(entries, Fix);

        Assert.That(groups, Has.Count.EqualTo(3));
        Assert.That(groups.Select(g => g.FilePath).ToArray(), Is.EqualTo(new[] { "src/A.cs", "src/B.cs", "src/C.cs" }));
        Assert.That(groups.Select(g => g.SiteCount).ToArray(), Is.EqualTo(new[] { 3, 3, 1 }));
        Assert.That(groups.Select(g => g.Reasons.Select(r => (r.Reason, r.Count)).ToArray()).ToArray(), Is.EqualTo(new[]
        {
            new[] { (nameof(CallSiteStatus.Ambiguous), 1), (nameof(CallSiteStatus.NoCandidateIntroducible), 2) },
            new[] { (nameof(CallSiteStatus.Ambiguous), 2), (nameof(CallSiteStatus.NoCandidateIntroducible), 1) },
            new[] { (nameof(CallSiteStatus.Ambiguous), 1) },
        }));
        Assert.That(groups.Select(g => g.Lines.ToArray()).ToArray(), Is.EqualTo(new[] { new[] { 4, 12 }, new[] { 10, 30 }, new[] { 5 } }));
        Assert.That(groups.Select(g => g.Candidates.ToArray()).ToArray(), Is.EqualTo(new[]
        {
            Array.Empty<string>(),
            new[] { "Beta", "alpha", "zeta" },
            Array.Empty<string>(),
        }));
        Assert.That(groups.Select(g => g.SuggestedFix).ToArray(), Is.EqualTo(new[] { Fix, Fix, Fix }));
    }

    [Test]
    public void FromRetarget_GroupsUnresolvedSites()
    {
        var sites = new List<UnresolvedSite>
        {
            new("src/B.cs", 30, "b.Run()", RetargetRefusalReason.Ambiguous, new[] { "alpha" }),
            new("src/A.cs", 12, "a.Get()", RetargetRefusalReason.NoCandidateIntroducible, Array.Empty<string>()),
            new("src/C.cs", 3, "c.Run()", RetargetRefusalReason.NoCandidateIntroducible, Array.Empty<string>()),
            new("src/B.cs", 10, "b.Put()", RetargetRefusalReason.NonSimpleReceiver, Array.Empty<string>()),
            new("src/A.cs", 12, "a.Get()", RetargetRefusalReason.NoCandidateIntroducible, Array.Empty<string>()),
        };

        var groups = UnresolvedCallSiteGroups.FromRetarget(sites, Fix);

        Assert.That(groups, Has.Count.EqualTo(3));
        Assert.That(groups.Select(g => g.FilePath).ToArray(), Is.EqualTo(new[] { "src/A.cs", "src/B.cs", "src/C.cs" }));
        Assert.That(groups.Select(g => g.SiteCount).ToArray(), Is.EqualTo(new[] { 2, 2, 1 }));
        Assert.That(groups.Select(g => g.Reasons.Select(r => (r.Reason, r.Count)).ToArray()).ToArray(), Is.EqualTo(new[]
        {
            new[] { (nameof(RetargetRefusalReason.NoCandidateIntroducible), 2) },
            new[] { (nameof(RetargetRefusalReason.Ambiguous), 1), (nameof(RetargetRefusalReason.NonSimpleReceiver), 1) },
            new[] { (nameof(RetargetRefusalReason.NoCandidateIntroducible), 1) },
        }));
        Assert.That(groups.Select(g => g.Lines.ToArray()).ToArray(), Is.EqualTo(new[] { new[] { 12 }, new[] { 10, 30 }, new[] { 3 } }));
        Assert.That(groups.Select(g => g.Candidates.ToArray()).ToArray(), Is.EqualTo(new[] { Array.Empty<string>(), new[] { "alpha" }, Array.Empty<string>() }));
        Assert.That(groups.Select(g => g.SuggestedFix).ToArray(), Is.EqualTo(new[] { Fix, Fix, Fix }));
    }

    [Test]
    public void FromSkipped_GroupsByFullPathWithReasonCounts()
    {
        var root = Path.GetTempPath();
        var fileA = new FilePathWrapper(Path.Combine(root, "A.cs"), root, validated: true);
        var fileB = new FilePathWrapper(Path.Combine(root, "B.cs"), root, validated: true);
        var sites = new List<SkippedCallSite>
        {
            new(fileB, 30, "no receiver"),
            new(fileA, 12, "no receiver"),
            new(fileB, 10, "no receiver"),
        };

        var groups = UnresolvedCallSiteGroups.FromSkipped(sites, Fix);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(groups.Select(g => g.FilePath).ToArray(), Is.EqualTo(new[] { fileA.Absolute, fileB.Absolute }));
            Assert.That(groups.Select(g => g.SiteCount).ToArray(), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(groups.Select(g => g.Lines.ToArray()).ToArray(), Is.EqualTo(new[] { new[] { 12 }, new[] { 10, 30 } }));
            Assert.That(groups[1].Reasons.Select(r => (r.Reason, r.Count)).ToArray(), Is.EqualTo(new[] { ("no receiver", 2) }));
        }
    }

    [Test]
    public void FormatLine_CarriesFileCountAndCallSiteFixupKeys()
    {
        var group = new UnresolvedCallSiteGroup(
            "src/A.cs",
            17,
            new[] { new UnresolvedReasonCount(nameof(RetargetRefusalReason.Ambiguous), 15), new UnresolvedReasonCount(nameof(RetargetRefusalReason.NoCandidateIntroducible), 2) },
            new[] { 4, 12 },
            Array.Empty<string>(),
            Fix);

        var line = UnresolvedCallSiteGroups.FormatLine(group);

        Assert.That(line, Does.Contain(group.FilePath));
        Assert.That(line, Does.Contain(group.SiteCount.ToString()));
        Assert.That(line, Does.Contain("src/A.cs:4"));
        Assert.That(line, Does.Contain("src/A.cs:12"));
    }

    [Test]
    public void FormatLine_ReceiverContainsCallOnly_NamesSitesWithoutCallSiteFixups()
    {
        var group = new UnresolvedCallSiteGroup(
            "src/A.cs",
            2,
            new[] { new UnresolvedReasonCount(nameof(RetargetRefusalReason.ReceiverHasSideEffect), 2) },
            new[] { 4, 12 },
            Array.Empty<string>(),
            Fix);

        var line = UnresolvedCallSiteGroups.FormatLine(group);

        Assert.That(line, Does.Not.Contain("callSiteFixups"));
        Assert.That(line, Does.Contain("src/A.cs:4"));
        Assert.That(line, Does.Contain("src/A.cs:12"));
    }

    [Test]
    public void FormatLine_OtherReason_KeepsCallSiteFixupKeys()
    {
        var group = new UnresolvedCallSiteGroup(
            "src/A.cs",
            1,
            new[] { new UnresolvedReasonCount(nameof(RetargetRefusalReason.Ambiguous), 1) },
            new[] { 4 },
            Array.Empty<string>(),
            Fix);

        var line = UnresolvedCallSiteGroups.FormatLine(group);

        Assert.That(line, Does.Contain("callSiteFixups keys:"));
    }

    // No callSiteFixups entry is applied to a site refused for one of these reasons.
    [TestCase(RetargetRefusalReason.MethodGroup)]
    [TestCase(RetargetRefusalReason.NameOfUse)]
    [TestCase(RetargetRefusalReason.ConditionalAccess)]
    [TestCase(RetargetRefusalReason.DocCommentReference)]
    [TestCase(RetargetRefusalReason.InsideOldClass)]
    [TestCase(RetargetRefusalReason.ReceiverNotOldClass)]
    [TestCase(RetargetRefusalReason.MissingAccessor)]
    public void FormatLine_UnfixableReason_NamesSitesWithoutCallSiteFixups(RetargetRefusalReason reason)
    {
        var sites = new List<UnresolvedSite> { new("src/A.cs", 4, "a.Run", reason, Array.Empty<string>()) };

        var line = UnresolvedCallSiteGroups.FormatLine(UnresolvedCallSiteGroups.FromRetarget(sites, Fix).Single());

        Assert.That(line, Does.Not.Contain("callSiteFixups keys"));
        Assert.That(line, Does.Contain("src/A.cs:4"));
    }

    [TestCase(RetargetRefusalReason.NoCandidateIntroducible)]
    [TestCase(RetargetRefusalReason.Ambiguous)]
    [TestCase(RetargetRefusalReason.HolderNotSupported)]
    [TestCase(RetargetRefusalReason.MissingInitializerTemplate)]
    [TestCase(RetargetRefusalReason.InitializerNotDerivable)]
    public void FormatLine_FixableReason_ListsCallSiteFixupKey(RetargetRefusalReason reason)
    {
        var sites = new List<UnresolvedSite> { new("src/A.cs", 4, "a.Run()", reason, Array.Empty<string>()) };

        var line = UnresolvedCallSiteGroups.FormatLine(UnresolvedCallSiteGroups.FromRetarget(sites, Fix).Single());

        Assert.That(line, Does.Contain("callSiteFixups keys: src/A.cs:4"));
    }

    [Test]
    public void FormatLine_MixedReasons_ListsFixupKeysOnlyForFixableSites()
    {
        var sites = new List<UnresolvedSite>
        {
            new("src/A.cs", 4, "a.Run()", RetargetRefusalReason.Ambiguous, Array.Empty<string>()),
            new("src/A.cs", 12, "a.Run", RetargetRefusalReason.MethodGroup, Array.Empty<string>()),
        };

        var line = UnresolvedCallSiteGroups.FormatLine(UnresolvedCallSiteGroups.FromRetarget(sites, Fix).Single());

        const string marker = "callSiteFixups keys: ";
        Assert.That(line, Does.Contain(marker));
        var keys = line.Substring(line.IndexOf(marker, StringComparison.Ordinal) + marker.Length).Split(';')[0];
        Assert.That(keys, Does.Contain("src/A.cs:4"));
        Assert.That(keys, Does.Not.Contain("src/A.cs:12"));
        Assert.That(line, Does.Contain("src/A.cs:12"), "the site that takes no fixup is still named");
    }
}
