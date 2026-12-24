using RoslynSentinel.Common.ErrorVocabulary;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Adding a constructor parameter chooses the constructor: one instance constructor needs no snippet, several need a
/// snippet that selects one (Ambiguous otherwise, never the first), and a snippet that selects a static
/// constructor is TargetIneligible. Engine-level, through <see cref="SignatureEditEngine"/>.
/// </summary>
[TestFixture]
[Category("SignatureEditEngine")] // sentinel:auto-category
public class ConstructorSelectionTests
{
    private const string FilePath = "ContosoOrders.Core/Svc.cs";

    private const string TwoConstructors = """
    namespace ContosoOrders.Core;

    public class Config { }

    public class Svc
    {
        public Svc(int a) { }

        public Svc(string s) { }
    }
    """;

    private const string StaticAndInstance = """
    namespace ContosoOrders.Core;

    public class Config { }

    public class Svc
    {
        static Svc() { }

        public Svc(int a) { }
    }
    """;

    private static SignatureEditEngine EngineFor(InMemoryWorkspace workspace) =>
        Support.Basic.TestEngines.SignatureEditEngine(workspace.Manager);

    [Test]
    public async Task AddConstructorParameter_TwoConstructors_NoSnippet_IsAmbiguousWithBoth()
    {
        using var workspace = InMemoryWorkspace.Create((FilePath, TwoConstructors));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await EngineFor(workspace).AddConstructorParameterAsync(workspace.PathOf(FilePath), "Svc", "config", "Config");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates!.Select(c => c.Kind), Is.All.EqualTo("constructor"));
        Assert.That(ex.Candidates!.Select(c => c.Line).Distinct().Count(), Is.EqualTo(2));
    }

    [Test]
    public async Task AddConstructorParameter_TwoConstructors_SnippetInSecond_EditsSecond()
    {
        using var workspace = InMemoryWorkspace.Create((FilePath, TwoConstructors));

        var result = await EngineFor(workspace).AddConstructorParameterAsync(workspace.PathOf(FilePath), "Svc", "config", "Config", contextSnippet: "public Svc(string s) { }");

        Assert.That(result.UpdatedText, Does.Contain("Svc(string s, Config config)"));
        Assert.That(result.UpdatedText, Does.Contain("Svc(int a)"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Svc(int a, Config config)"));
    }

    [Test]
    public async Task AddConstructorParameter_StaticAndInstanceConstructor_EditsTheInstanceOne()
    {
        using var workspace = InMemoryWorkspace.Create((FilePath, StaticAndInstance));

        var result = await EngineFor(workspace).AddConstructorParameterAsync(workspace.PathOf(FilePath), "Svc", "config", "Config");

        Assert.That(result.UpdatedText, Does.Contain("Svc(int a, Config config)"));
        Assert.That(result.UpdatedText, Does.Contain("static Svc()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("static Svc(Config"));
    }

    [Test]
    public async Task AddConstructorParameter_SnippetSelectsStaticConstructor_IsTargetIneligible()
    {
        using var workspace = InMemoryWorkspace.Create((FilePath, StaticAndInstance));

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await EngineFor(workspace).AddConstructorParameterAsync(workspace.PathOf(FilePath), "Svc", "config", "Config", contextSnippet: "static Svc() { }");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task AddConstructorParameterWithCallSites_TwoConstructors_NoSnippet_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FilePath, TwoConstructors));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await EngineFor(workspace).AddConstructorParameterWithCallSitesAsync(workspace.PathOf(FilePath), "Svc", "config", "Config", new() { ["*"] = "cfg" });
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!, Has.Count.EqualTo(2));
    }
}
