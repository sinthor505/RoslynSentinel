using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ForwarderRetargetEngine.RetargetAsync with deriveInitializers: true and no introduceInitializers templates. Each
// holder's initializer is derived from the holder's own initialization source (a generic factory call, an object creation,
// a target-typed new, a provider lookup). Sources and holders the derivation cannot rewrite are refused with a typed
// reason, and an explicit template wins over derivation. The engine does not apply changes, so the assertions read the
// new Shapes.cs text from result.Changes and the typed result fields.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ForwarderDeriveInitializerTests
{
    private const string ShapesFileName = "Shapes.cs";

    // New is the forwarding target. Old forwards M to New and is constructed from an IWs. Make and Factories build Old
    // and New generically or by a factory method, and Provider stands in for a service provider.
    private const string EngineTypes = """
        namespace Shapes;

        public interface IWs
        {
        }

        public sealed class Ws : IWs
        {
        }

        public class New
        {
            public New(IWs ws)
            {
            }

            public int M(int x) => x;
        }

        public class Old
        {
            private readonly New _new = new New(new Ws());

            public Old(IWs ws)
            {
            }

            [System.Obsolete("Use New.M")] public int M(int x) => _new.M(x);
        }

        public static class Make
        {
            public static T Create<T>(IWs ws) where T : class => (T)Activator.CreateInstance(typeof(T), ws)!;

            public static T Build<T>(IWs ws) where T : class => (T)Activator.CreateInstance(typeof(T), ws)!;
        }

        public static class Factories
        {
            public static Old OldFor(IWs ws) => new Old(ws);
        }

        public sealed class Provider
        {
            public T GetRequiredService<T>() where T : class => (T)Activator.CreateInstance(typeof(T), new Ws())!;
        }
        """;

    private static string Program(string callerClass) => EngineTypes + "\n\n" + callerClass + "\n";

    // The old field is assigned in a method that takes the workspace handle; both forwarded calls go through it.
    private static string SetupCaller(string assignment) => $$"""
        public class Caller
        {
            private Old _old = null!;

            public void Setup(Ws ws)
            {
                {{assignment}}
            }

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string SetUpCaller = """
        public class Caller
        {
            private Old _old = null!;

            [SetUp]
            public void Setup()
            {
                var provider = new Provider();
                _old = provider.GetRequiredService<Old>();
            }

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    // A second old-class receiver of the same type, created in Run(): its call must not be rewritten to the field planned for _old.
    private const string SetUpCallerWithSecondHolder = """
        public class Caller
        {
            private Old _old = null!;

            [SetUp]
            public void Setup()
            {
                var provider = new Provider();
                _old = provider.GetRequiredService<Old>();
            }

            public void Run()
            {
                _old.M(1);
                var other = new Old(new Ws());
                other.M(2);
            }
        }
        """;

    // The holder is injected through the constructor and assigned with a coalesce, which the introducer does not support.
    private const string CoalesceCaller = """
        public class Caller
        {
            private Old _old;

            public Caller(Old old, Ws ws)
            {
                _old = old ?? new Old(ws);
            }

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private static Task<ForwarderRetargetResult> DeriveAsync(InMemoryWorkspace workspace, IReadOnlyDictionary<string, string>? templates)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, null, templates, false, deriveInitializers: true, cancellationToken: CancellationToken.None);
    }

    // The changed Shapes.cs text, or the workspace text when the engine left the document untouched (it may omit it).
    private static string ChangedTextOf(ForwarderRetargetResult result, InMemoryWorkspace workspace)
    {
        var path = workspace.PathOf(ShapesFileName);
        var matches = result.Changes
            .Where(pair => string.Equals(pair.Key.Absolute, path, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        return matches.Count == 0 ? workspace.ReadText(ShapesFileName) : matches.Single();
    }

    [Test]
    public async Task CreateGeneric_SwapsTypeArgument()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller("_old = Make.Create<Old>(ws);"))));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(result.Retargeted.Count, Is.GreaterThan(0));
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("Make.Create<New>(ws)"));
    }

    [Test]
    public async Task ObjectCreation_SwapsCreatedType()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller("_old = new Old(ws);"))));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(result.Retargeted.Count, Is.GreaterThan(0));
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("new New(ws)"));
    }

    [Test]
    public async Task ProviderLocalGetRequiredService_SwapsTypeArgument()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetUpCaller)));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(result.Retargeted.Count, Is.GreaterThan(0));
        var text = ChangedTextOf(result, workspace);
        var setupStart = text.IndexOf("public void Setup()", StringComparison.Ordinal);
        var runStart = text.IndexOf("public void Run()", StringComparison.Ordinal);
        Assert.That(setupStart, Is.GreaterThanOrEqualTo(0));
        Assert.That(runStart, Is.GreaterThan(setupStart));
        var setup = text.Substring(setupStart, runStart - setupStart);
        Assert.That(setup, Does.Contain("provider.GetRequiredService<New>()"));
    }

    [Test]
    public async Task FactoryCall_IsRefusedInitializerNotDerivable()
    {
        var source = Program(SetupCaller("_old = Factories.OldFor(ws);"));
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.InitializerNotDerivable));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(source));
    }

    [Test]
    public async Task ImplicitObjectCreation_IsRefusedInitializerNotDerivable()
    {
        var source = Program(SetupCaller("_old = new(ws);"));
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.InitializerNotDerivable));
        Assert.That(ChangedTextOf(result, workspace), Is.EqualTo(source));
    }

    [Test]
    public async Task CoalesceCtorInjectedHolder_IsRefusedHolderInitializationNotSupported()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(CoalesceCaller)));

        var result = await DeriveAsync(workspace, null);

        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.HolderInitializationNotSupported));
    }

    [Test]
    public async Task ExplicitTemplate_WinsOverDerivation()
    {
        var templates = new Dictionary<string, string> { ["New"] = "Make.Build<New>({arg1})" };
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller("_old = Make.Create<Old>(ws);"))));

        var result = await DeriveAsync(workspace, templates);

        Assert.That(result.Unresolved, Is.Empty);
        var text = ChangedTextOf(result, workspace);
        Assert.That(text, Does.Contain("Make.Build<New>(ws)"));
        Assert.That(text, Does.Not.Contain("Make.Create<New>("));
    }

    [Test]
    public async Task SecondHolder_WithDeriveInitializers_IsNotRewritten()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetUpCallerWithSecondHolder)));

        var result = await DeriveAsync(workspace, null);

        Assert.That(ChangedTextOf(result, workspace), Does.Contain("other.M(2);"));
        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Retargeted.Any(site => site.OldText.Contains("other", StringComparison.Ordinal)), Is.False);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.HolderNotSupported));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { "_old" }));
    }
}
