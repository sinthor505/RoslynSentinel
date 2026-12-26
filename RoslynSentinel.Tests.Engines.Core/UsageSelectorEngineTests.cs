using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>A signature entry and symbolKind narrow a usage search; a filter that empties the matches is NotFound with rows.</summary>
[TestFixture]
[Category("SymbolNavigationEngine")]
public class UsageSelectorEngineTests
{
    private const string FileName = "A.cs";

    private const string Overloads = """
        public class Holder
        {
            public void Run(int x) { }
            public void Run(string s) { }
            public void CallInt() { Run(1); }
            public void CallString() { Run("a"); }
        }
        """;

    private const string Constructors = """
        public class Svc
        {
            public Svc() { }
            public Svc(int x) { }
        }
        public class User
        {
            public void UseDefault() { var a = new Svc(); }
            public void UseInt() { var b = new Svc(1); }
        }
        """;

    private const string Kinds = """
        public class A { public void Item() { } }
        public class B { public int Item { get; set; } }
        public class C { public int Item; }
        public class D { public event System.Action? Item; }
        public class Item { }
        """;

    private sealed record Harness(IWorkspaceManager Workspace, SymbolNavigationEngine Engine) : IDisposable
    {
        public void Dispose() => Workspace.Dispose();
    }

    private static Harness Create(string source)
    {
        var workspace = FakeWorkspaceManager.ReadWrite();
        var engine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace);
        workspace.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, source)]));
        return new Harness(workspace, engine);
    }

    private static string? Entry(string written)
    {
        var entry = SignatureEntries.TrySplitSignature(written, out _);
        Assert.That(entry, Is.Not.Null);
        return entry;
    }

    private static int DeclarationLine(ISymbol symbol) => symbol.Locations[0].GetLineSpan().StartLinePosition.Line + 1;

    // Runs each row's first selection and expects it to resolve to that row's declaration.
    private static async Task AssertRowsSelectOnRetryAsync(Harness h, string? filePath, string name, IReadOnlyList<AmbiguousCandidate> rows)
    {
        foreach (var row in rows)
        {
            var selection = row.Selections![0];
            var written = selection.Name ?? name;
            var entry = SignatureEntries.TrySplitSignature(written, out var bareName);
            var retry = await h.Engine.FindCallersWithTargetAsync(
                selection.FilePath ?? filePath,
                entry is null ? written : bareName,
                selection.ContextSnippet,
                containingType: selection.ContainerName,
                signatureEntry: entry);

            Assert.That(DeclarationLine(retry.Target.Symbol!), Is.EqualTo(row.Line));
        }
    }

    [TestCase(null, null)]
    [TestCase(FileName, null)]
    [TestCase(null, "public void Run(int x) { }")]
    [TestCase(FileName, "public void Run(int x) { }")]
    public async Task Callers_Signature_SelectsOverload(string? filePath, string? snippet)
    {
        using var h = Create(Overloads);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Run", snippet, signatureEntry: Entry("Run(int)"));

        Assert.That(hits.Items.Select(c => c.CallerMethod), Is.EqualTo(new[] { "CallInt" }));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_SignatureWithoutAnnotation_SelectsAnnotatedOverload(string? filePath)
    {
        using var h = Create("""
        #nullable enable
        public class Worker
        {
            public void Run(int x) { }
            public void Run(string? s) { }
            public void CallInt() { Run(1); }
            public void CallString() { Run("a"); }
        }
        """);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Run", signatureEntry: Entry("Run(string)"));

        Assert.That(hits.Items.Select(c => c.CallerMethod), Is.EqualTo(new[] { "CallString" }));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_SnippetMatchingBothOverloads_SignatureNarrows(string? filePath)
    {
        using var h = Create(Overloads);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Run", "public void Run(", signatureEntry: Entry("Run(int)"));

        Assert.That(hits.Items.Select(c => c.CallerMethod), Is.EqualTo(new[] { "CallInt" }));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_SignatureRejectsTheSnippetTarget_ListsRows(string? filePath)
    {
        using var h = Create(Overloads);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Engine.FindCallersWithTargetAsync(filePath, "Run", "public void Run(string s) { }", signatureEntry: Entry("Run(int)")));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.Candidates, Is.Not.Empty);
        await AssertRowsSelectOnRetryAsync(h, filePath, "Run", ex.Candidates!);
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Implementations_Signature_SelectsOverload(string? filePath)
    {
        using var h = Create("""
            public interface IRunner
            {
                void Run(int x);
                void Run(string s);
            }
            public class Runner : IRunner
            {
                public void Run(int x) { }
                public void Run(string s) { }
            }
            """);

        var hits = await h.Engine.FindImplementationsWithTargetAsync(filePath, "Run", signatureEntry: Entry("Run(int)"));

        Assert.That(hits.Items, Has.Count.EqualTo(1));
        Assert.That(hits.Items[0].TypeName, Is.EqualTo("Runner.Run(int)"));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_ConstructorSignature_SelectsThatConstructor(string? filePath)
    {
        using var h = Create(Constructors);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Svc", signatureEntry: Entry("Svc(int)"));

        Assert.That(((IMethodSymbol)hits.Target.Symbol!).Parameters, Has.Length.EqualTo(1));
        Assert.That(hits.Items.Select(c => c.CallerMethod), Is.EqualTo(new[] { "UseInt" }));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_SymbolKindMethod_SelectsConstructor(string? filePath)
    {
        using var h = Create("""
            public class Svc { public Svc() { } }
            public class User { public void Use() { var a = new Svc(); } }
            """);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Svc", symbolKind: SymbolKindFilter.method);

        Assert.That(hits.Target.Symbol, Is.InstanceOf<IMethodSymbol>());
        Assert.That(((IMethodSymbol)hits.Target.Symbol!).MethodKind, Is.EqualTo(MethodKind.Constructor));
        Assert.That(hits.Items.Select(c => c.CallerMethod), Is.EqualTo(new[] { "Use" }));
    }

    [Test]
    public async Task Callers_SymbolKindType_SelectsTypeOverItsConstructorsWithoutSelection()
    {
        using var h = Create(Constructors);

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Svc", symbolKind: SymbolKindFilter.type);

        Assert.That(hits.Target.Symbol, Is.InstanceOf<INamedTypeSymbol>());
        Assert.That(hits.Target.Selection, Is.Null);
    }

    [TestCase(null, SymbolKindFilter.method, SymbolKind.Method, "A")]
    [TestCase(FileName, SymbolKindFilter.method, SymbolKind.Method, "A")]
    [TestCase(null, SymbolKindFilter.property, SymbolKind.Property, "B")]
    [TestCase(FileName, SymbolKindFilter.property, SymbolKind.Property, "B")]
    [TestCase(null, SymbolKindFilter.field, SymbolKind.Field, "C")]
    [TestCase(FileName, SymbolKindFilter.field, SymbolKind.Field, "C")]
    [TestCase(null, SymbolKindFilter.@event, SymbolKind.Event, "D")]
    [TestCase(FileName, SymbolKindFilter.@event, SymbolKind.Event, "D")]
    [TestCase(null, SymbolKindFilter.type, SymbolKind.NamedType, null)]
    [TestCase(FileName, SymbolKindFilter.type, SymbolKind.NamedType, null)]
    public async Task Callers_EachSymbolKind_SelectsItsDeclaration(string? filePath, SymbolKindFilter filter, SymbolKind expected, string? containingType)
    {
        using var h = Create(Kinds);

        var hits = await h.Engine.FindCallersWithTargetAsync(filePath, "Item", symbolKind: filter);

        Assert.That(hits.Target.Symbol!.Kind, Is.EqualTo(expected));
        Assert.That(hits.Target.Symbol.ContainingType?.Name, Is.EqualTo(containingType));
    }

    [Test]
    public async Task Callers_SymbolKindProperty_IncludesPositionalRecordProperty()
    {
        using var h = Create("""
            public record Pair(int Left);
            public class Other { public void Left() { } }
            """);

        var hits = await h.Engine.FindCallersWithTargetAsync(null, "Left", symbolKind: SymbolKindFilter.property);

        Assert.That(hits.Target.Symbol!.ContainingType.Name, Is.EqualTo("Pair"));
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Callers_SignatureMiss_ListsRowsThatSelectOnRetry(string? filePath)
    {
        using var h = Create(Overloads);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(filePath, "Run", signatureEntry: Entry("Run(double)")));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        await AssertRowsSelectOnRetryAsync(h, filePath, "Run", ex.Candidates!);
    }

    [TestCase(null)]
    [TestCase(FileName)]
    public async Task Implementations_SymbolKindMiss_ListsRowsThatSelectOnRetry(string? filePath)
    {
        using var h = Create(Overloads);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindImplementationsWithTargetAsync(filePath, "Run", symbolKind: SymbolKindFilter.property));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        await AssertRowsSelectOnRetryAsync(h, filePath, "Run", ex.Candidates!);
    }

    [TestCase(null, true)]
    [TestCase(FileName, true)]
    [TestCase(null, false)]
    [TestCase(FileName, false)]
    public async Task PrimaryConstructor_CannotBeSelected_AndTheRowSelectsTheType(string? filePath, bool bySignature)
    {
        using var h = Create("public class Point(int x) { public int X => x; }");

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(
            filePath,
            "Point",
            signatureEntry: bySignature ? Entry("Point(int)") : null,
            symbolKind: bySignature ? SymbolKindFilter.any : SymbolKindFilter.method));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
        Assert.That(ex.Candidates, Has.Count.EqualTo(1));
        await AssertRowsSelectOnRetryAsync(h, filePath, "Point", ex.Candidates!);
    }

    [TestCase(null, true)]
    [TestCase(FileName, true)]
    [TestCase(null, false)]
    [TestCase(FileName, false)]
    public async Task StaticConstructor_IsNeverSelected(string? filePath, bool bySignature)
    {
        using var h = Create("""
            public class Cache
            {
                static Cache() { }
            }
            """);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => h.Engine.FindCallersWithTargetAsync(
            filePath,
            "Cache",
            signatureEntry: bySignature ? Entry("Cache()") : null,
            symbolKind: bySignature ? SymbolKindFilter.any : SymbolKindFilter.method));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Symbol));
    }
}
