using System.Reflection;
using RoslynSentinel.Common;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Rendering;

namespace RoslynSentinel.Tests.Server;

// Pins the symbol purpose text through the renderer's public const in one test, so that test carries the message-text category.
// The rest assert typed fields only: hint Tool and Arguments, the hint count, and the pending reasons passed to OnPending.
[TestFixture]
public class TargetNotFoundHintRendererTests
{
    private const string SymbolName = "Foo";
    private const string SampleName = "Sample";

    private static readonly RenderContext CallableContext = new RenderContext(null, _ => true);

    [Test]
    [Category("MessageTextSubject")]
    public void SymbolKey_RendersSearchSymbolWithName()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.Symbol, MissingTargetKinds.Class, SymbolName);

        var hints = renderer.Render(fact, CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("Search"));
        Assert.That(
            hints[0].Arguments,
            Is.EqualTo(new Dictionary<string, string> { ["mode"] = TargetNotFoundHintRenderer.SymbolMode, ["query"] = SymbolName }));
        Assert.That(hints[0].Text, Is.EqualTo(TargetNotFoundHintRenderer.SymbolPurpose));
    }

    [Test]
    public void FileKey_RendersListAll()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.File, MissingTargetKinds.File, "Sample.cs");

        var hints = renderer.Render(fact, CallableContext);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("ListAll"));
        Assert.That(hints[0].Arguments, Is.EqualTo(new Dictionary<string, string> { ["kind"] = "all" }));
    }

    [Test]
    public void FileKey_ListAllNotCallable_RendersListSolutionItems()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var context = new RenderContext(null, name => name != "ListAll");
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.File, MissingTargetKinds.File, "Sample.cs");

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Has.Count.EqualTo(1));
        Assert.That(hints[0].Tool, Is.EqualTo("ListSolutionItems"));
    }

    [Test]
    public void SymbolKey_NullName_ReportsPending()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var reasons = new List<string>();
        var context = new RenderContext(null, _ => true, reason => reasons.Add(reason));
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.Symbol, MissingTargetKinds.Class, null);

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Is.Empty);
        Assert.That(reasons, Is.EqualTo(new[] { TargetNotFoundHintRenderer.SymbolNoNamePendingReason }));
    }

    [Test]
    public void GitTargetKey_ReportsPending()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var reasons = new List<string>();
        var context = new RenderContext(null, _ => true, reason => reasons.Add(reason));
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.GitTarget, MissingTargetKinds.GitTarget, SampleName);

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Is.Empty);
        Assert.That(reasons, Is.EqualTo(new[] { TargetNotFoundHintRenderer.GitTargetPendingReason }));
    }

    [Test]
    public void OtherKey_ReportsPending()
    {
        IFactRenderer renderer = new TargetNotFoundHintRenderer();
        var reasons = new List<string>();
        var context = new RenderContext(null, _ => true, reason => reasons.Add(reason));
        var fact = new TargetNotFoundHint(TargetNotFoundHintKey.Other, MissingTargetKinds.Snippet, SampleName);

        var hints = renderer.Render(fact, context);

        Assert.That(hints, Is.Empty);
        Assert.That(reasons, Is.EqualTo(new[] { TargetNotFoundHintRenderer.OtherPendingReason }));
    }

    [Test]
    public void EveryMissingTargetKind_MapsToAKey()
    {
        var kinds = typeof(MissingTargetKinds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (Name: field.Name, Kind: (string)field.GetRawConstantValue()!))
            .ToList();
        Assert.That(kinds, Is.Not.Empty, "No string constants found on MissingTargetKinds; the reflection lookup is broken.");

        foreach (var (name, kind) in kinds)
        {
            var label = $"MissingTargetKinds.{name}";

            int setCount = (MissingTargetKinds.FileKinds.Contains(kind) ? 1 : 0)
                + (MissingTargetKinds.SymbolKinds.Contains(kind) ? 1 : 0)
                + (MissingTargetKinds.UnmappedKinds.Contains(kind) ? 1 : 0);
            Assert.That(setCount, Is.EqualTo(1), $"{label} must be in exactly one of FileKinds, SymbolKinds, UnmappedKinds.");

            TargetNotFoundHintKey expected;
            if (string.Equals(kind, MissingTargetKinds.GitTarget, StringComparison.OrdinalIgnoreCase))
            {
                expected = TargetNotFoundHintKey.GitTarget;
            }
            else if (MissingTargetKinds.SymbolKinds.Contains(kind))
            {
                expected = TargetNotFoundHintKey.Symbol;
            }
            else if (MissingTargetKinds.FileKinds.Contains(kind))
            {
                expected = TargetNotFoundHintKey.File;
            }
            else
            {
                expected = TargetNotFoundHintKey.Other;
            }

            var fact = TargetNotFoundHint.From(kind, SampleName);

            Assert.That(fact.Key, Is.EqualTo(expected), label);
            Assert.That(fact.MissingTargetKind, Is.EqualTo(kind), label);
            Assert.That(fact.MissingTargetName, Is.EqualTo(SampleName), label);
        }
    }

    [Test]
    public void UnknownKind_MapsToOther()
    {
        var fact = TargetNotFoundHint.From("no such kind", null);

        Assert.That(fact.Key, Is.EqualTo(TargetNotFoundHintKey.Other));
    }
}
