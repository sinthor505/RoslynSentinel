using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ForwarderRetargetEngine.RetargetAsync in property forwarder mode: a property named in memberNames whose accessors forward to the
// same-named member of a holder has the accessor path inserted before the member name at each outside site. Assertions read the new
// document text and the typed result fields (refusal reasons, dispositions), never message text.
[TestFixture]
public class ForwarderPropertyRetargetTests
{
    private const string FileName = "Shapes.cs";

    private static readonly Dictionary<string, string> CountAccessor = new() { ["Count"] = "LoadTracking" };

    // Old.Count forwards to Target.Count through the private holder _target; LoadTracking is the public accessor for that holder.
    private static string ShapesSource(string callerMembers, string oldMembers = "") =>
        $$"""
        namespace Shapes;

        public class Target
        {
            public int Count { get; set; }

            public static int Total { get; set; }

            public void M(int x)
            {
            }
        }

        public interface IOld
        {
            int Count { get; set; }
        }

        public class Old : IOld
        {
            private readonly Target _target = new Target();

            public Target LoadTracking => _target;

            public int Count { get => _target.Count; set => _target.Count = value; }

            public static int Total { get => Target.Total; set => Target.Total = value; }

            public void M(int x) => _target.M(x);

            {{oldMembers}}
        }

        public class Caller
        {
            private readonly Old _old = new Old();

            {{callerMembers}}
        }
        """;

    [TestCase("public int Run() { return _old.Count; }", "_old.Count;", "_old.LoadTracking.Count;")]
    [TestCase("public void Run() { _old.Count = 3; }", "_old.Count = 3;", "_old.LoadTracking.Count = 3;")]
    [TestCase("public void Run() { _old.Count += 1; }", "_old.Count += 1;", "_old.LoadTracking.Count += 1;")]
    [TestCase("public int? Run() { return _old?.Count; }", "_old?.Count;", "_old?.LoadTracking.Count;")]
    public async Task PropertySite_AccessorInsertedBeforeName(string callerMembers, string before, string after)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource(callerMembers)));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original.Replace(before, after)));
    }

    [Test]
    public async Task StaticHolderProperty_QualifierRepointedWithoutAccessor()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return Old.Total; } public Old Expose() => _old;")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Total" }, null);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original.Replace("return Old.Total;", "return Target.Total;")));
    }

    [Test]
    public async Task MissingAccessor_RefusedWithHolderNamed()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, null);

        Assert.That(result.Retargeted, Is.Empty);
        var site = result.Unresolved.Single();
        Assert.That(site.Reason, Is.EqualTo(RetargetRefusalReason.MissingAccessor));
        Assert.That(site.RelatedNames, Is.EqualTo(new[] { "_target" }));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Count", ForwarderRefusal.MissingAccessor("_target")) }));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task NonForwarderProperty_RefusedWithCause()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }", "public int Other { get; set; }")));

        var result = await RetargetAsync(workspace, new[] { "Count", "Other" }, CountAccessor);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Other", ForwarderRefusal.Property) }));
    }

    [Test]
    public async Task SiteInsideOldClass_RefusedInsideOldClass()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource(string.Empty, "public int Twice() => Count * 2;")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.InsideOldClass));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task NameofSite_RefusedNameOfUse()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public string Run() { return nameof(_old.Count); }")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.NameOfUse));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task ObjectInitializerSite_RefusedWithNoReceiver()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public Old Run() { return new Old { Count = 4 }; }")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.ReceiverNotOldClass));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original));
    }

    // SymbolFinder may report the interface member's references for a property that implements it; a site typed as the interface is not a call of the forwarder.
    [Test]
    public async Task InterfaceTypedReceiver_NotRewritten()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run(IOld other) { return other.Count + _old.Count; }")));
        var original = workspace.ReadText(FileName);

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved.All(site => site.Reason == RetargetRefusalReason.ReceiverNotOldClass), Is.True);
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(original.Replace("_old.Count;", "_old.LoadTracking.Count;")));
    }

    [Test]
    public async Task OmittedMemberNames_DoesNotTouchProperties()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }")));

        var result = await RetargetAsync(workspace, null, CountAccessor);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Count", ForwarderRefusal.AccessorEntryWithoutProperty) }));
        Assert.That(ChangedTextOf(result, workspace), Does.Not.Contain("LoadTracking.Count"));
    }

    [Test]
    public async Task Cleanup_KeepsPropertyForwarderWithoutObsolete()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }")));

        var result = await RetargetAsync(workspace, new[] { "Count" }, CountAccessor);

        var disposition = result.Forwarders.Single();
        Assert.That(disposition.ForwarderName, Is.EqualTo("Count"));
        Assert.That(disposition.Kind, Is.EqualTo(ForwarderDispositionKind.KeptRemovalNotRequested));
        Assert.That(disposition.ObsoleteAdded, Is.False);
        Assert.That(ChangedTextOf(result, workspace), Does.Not.Contain("Obsolete"));
    }

    [Test]
    public async Task RemoveForwardersWithProperty_PropertyPartRefused()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }")));

        var result = await RetargetAsync(workspace, new[] { "Count", "M" }, CountAccessor, removeForwarders: true);

        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Count", ForwarderRefusal.PropertyNotRemovable) }));
        Assert.That(ChangedTextOf(result, workspace), Does.Not.Contain("LoadTracking.Count"));
    }

    [TestCase("Load Tracking")]
    [TestCase("LoadTracking()")]
    [TestCase("")]
    [TestCase("class")]
    public async Task BadAccessorText_Refused(string accessor)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, ShapesSource("public int Run() { return _old.Count; }")));
        var accessors = new Dictionary<string, string> { ["Count"] = accessor };

        await Assert.ThatAsync(async () => await RetargetAsync(workspace, new[] { "Count" }, accessors), Throws.TypeOf<InvalidArgumentException>());
    }

    private static Task<ForwarderRetargetResult> RetargetAsync(InMemoryWorkspace workspace, string[]? memberNames, Dictionary<string, string>? propertyAccessors, bool removeForwarders = false)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(FileName)), "Old", memberNames, null, null, removeForwarders, propertyAccessors: propertyAccessors, cancellationToken: CancellationToken.None);
    }

    // The changed document text, or the workspace text when the engine left the document untouched (it may omit it).
    private static string ChangedTextOf(ForwarderRetargetResult result, InMemoryWorkspace workspace)
    {
        var path = workspace.PathOf(FileName);
        var matches = result.Changes
            .Where(pair => string.Equals(pair.Key.Absolute, path, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        return matches.Count == 0 ? workspace.ReadText(FileName) : matches.Single();
    }
}
