using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ForwarderRetargetEngine.RetargetAsync when the old holder field is replaced by introduced fields: one field per
// target engine type, the field declaration and the initialization line, removal of the old field, the refusals for
// holders the introducer cannot support, and the modifiers and compile result of the introduced fields. The engine does
// not apply changes, so the assertions read the new document text from result.Changes and the typed result fields.
[TestFixture]
public class ForwarderIntroduceTests
{
    private const string ShapesFileName = "Shapes.cs";

    // Target and Other are the engine types Old forwards to. Old takes two arguments, so an initializer template can
    // refer to them as {arg1} and {arg2}.
    private const string EngineTypes = """
        namespace Shapes;

        public class Target
        {
            public Target(int a, int b)
            {
            }

            public void M(int x)
            {
            }
        }

        public class Other
        {
            public Other(int a)
            {
            }

            public void N(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _a = new Target(0, 0);
            private readonly Other _b = new Other(0);

            public Old(int a, int b)
            {
            }

            [System.Obsolete("Use Target.M")] public void M(int x) => _a.M(x);

            [System.Obsolete("Use Other.N")] public void N(int x) => _b.N(x);
        }
        """;

    // The old field is assigned in a method, so it is not readonly; both forwarders are called through it.
    private const string SetupCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
            }

            public void Run()
            {
                _old.M(1);
                _old.N(2);
            }
        }
        """;

    // One refused site (a non-simple receiver) still reads the old field, so the field must stay.
    private const string ProbeCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
            }

            public void Run()
            {
                _old.M(1);
                Pick(_old).M(2);
            }

            private static Old Pick(Old old) => old;
        }
        """;

    // The old field has a readonly declaration initializer and no other write.
    private const string InlineCaller = """
        public class Caller
        {
            private readonly Old _old = new Old(1, 2);

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string LocalVariableCaller = """
        public class Caller
        {
            private static Old Factory() => new Old(1, 2);

            public void Run()
            {
                var engine = Factory();
                engine.M(1);
            }
        }
        """;

    private const string TwoAssignmentsCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
            }

            public void Reset()
            {
                _old = new Old(3, 4);
            }

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string NoAssignmentCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string SubclassFieldCaller = """
        public class Derived : Old
        {
            public Derived() : base(1, 2)
            {
            }
        }

        public class Caller
        {
            private readonly Derived _old = new Derived();

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string InheritedFieldCaller = """
        public class CallerBase
        {
            protected readonly Old _old = new Old(1, 2);
        }

        public class Caller : CallerBase
        {
            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string SharedLineCaller = """
        public class Caller
        {
            private readonly Old _old = new Old(1, 2); private int _count;

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    // A second holder of the old class, reached through a local. Only _old is planned; the local must not be rewritten.
    private const string SecondHolderLocalCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
            }

            public void Run()
            {
                _old.M(1);
                var other = new Old(3, 4);
                other.M(2);
            }
        }
        """;

    // A second old-class field assigned once in Setup(). Only _old is planned; _old2 must not be rewritten.
    private const string SecondOldFieldCaller = """
        public class Caller
        {
            private Old _old = null!;
            private Old _old2 = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
                _old2 = new Old(3, 4);
            }

            public void Run()
            {
                _old.M(1);
                _old2.M(2);
            }
        }
        """;

    // As SecondOldFieldCaller, but the second holder is reached through this.
    private const string ThisQualifiedOtherHolderCaller = """
        public class Caller
        {
            private Old _old = null!;
            private Old _old2 = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
                _old2 = new Old(3, 4);
            }

            public void Run()
            {
                _old.M(1);
                this._old2.M(2);
            }
        }
        """;

    // The planned holder reached through this. Both calls are rewritten to the introduced field.
    private const string ThisQualifiedPlannedHolderCaller = """
        public class Caller
        {
            private Old _old = null!;

            public void Setup()
            {
                _old = new Old(1, 2);
            }

            public void Run()
            {
                _old.M(1);
                this._old.M(2);
            }
        }
        """;

    private static string Program(string callerClass) => EngineTypes + "\n\n" + callerClass + "\n";

    // The 1-based line of the first line of text that contains snippet.
    private static int LineOf(string text, string snippet)
    {
        var index = Array.FindIndex(text.Split('\n'), line => line.Contains(snippet, StringComparison.Ordinal));
        return index < 0 ? throw new InvalidOperationException($"'{snippet}' is not in the program text.") : index + 1;
    }

    private static string HolderCaller(string shape) => shape switch
    {
        "LocalVariable" => LocalVariableCaller,
        "AssignedInTwoPlaces" => TwoAssignmentsCaller,
        "NoInvocationInitializer" => NoAssignmentCaller,
        "SubclassField" => SubclassFieldCaller,
        "InheritedField" => InheritedFieldCaller,
        "SharedLine" => SharedLineCaller,
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown holder shape."),
    };

    private static Dictionary<string, string> Templates() => new()
    {
        ["Target"] = "new Target({arg1}, {arg2})",
        ["Other"] = "new Other({arg1})",
    };

    private static Task<ForwarderRetargetResult> RetargetAsync(InMemoryWorkspace workspace, IReadOnlyDictionary<string, string>? templates, Dictionary<string, string>? callSiteFixups = null)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, callSiteFixups, templates, false, cancellationToken: CancellationToken.None);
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

    // Compiles the single rewritten file against the runtime references and returns its error diagnostics.
    private static List<string> CompileErrors(string text)
    {
        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll" }
            .Select(assembly => (MetadataReference)MetadataReference.CreateFromFile(Path.Combine(frameworkDir, assembly)))
            .ToList();
        var tree = CSharpSyntaxTree.ParseText(text, path: ShapesFileName);
        var compilation = CSharpCompilation.Create("ForwarderIntroduceProof", new[] { tree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
    }

    [Test]
    public async Task FieldHeld_TwoTypesIntroduced_OldFieldRemovedWhenUnused()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller)));

        var result = await RetargetAsync(workspace, Templates());

        Assert.That(result.IntroducedFields.Count, Is.EqualTo(2));
        Assert.That(result.RemovedHolderFields.Count, Is.EqualTo(1));
        Assert.That(result.RemovedHolderFields[0].FieldName, Is.EqualTo("_old"));
        var text = ChangedTextOf(result, workspace);
        var setupStart = text.IndexOf("public void Setup()", StringComparison.Ordinal);
        var runStart = text.IndexOf("public void Run()", StringComparison.Ordinal);
        Assert.That(setupStart, Is.GreaterThanOrEqualTo(0));
        Assert.That(runStart, Is.GreaterThan(setupStart));
        var setup = text.Substring(setupStart, runStart - setupStart);
        var targetAssignment = setup.IndexOf("_target = new Target(1, 2);", StringComparison.Ordinal);
        var otherAssignment = setup.IndexOf("_other = new Other(1);", StringComparison.Ordinal);
        Assert.That(targetAssignment, Is.GreaterThanOrEqualTo(0));
        Assert.That(otherAssignment, Is.GreaterThan(targetAssignment));
    }

    [Test]
    public async Task InlineDeclarationInitializer_IntroducedBesideOldField()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(InlineCaller)));

        var result = await RetargetAsync(workspace, Templates());

        Assert.That(result.IntroducedFields.Single().FieldName, Is.EqualTo("_target"));
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("private readonly Target _target = new Target(1, 2);"));
    }

    [Test]
    public async Task OldFieldKept_WhenARefusedSiteStillUsesIt()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(ProbeCaller)));

        var result = await RetargetAsync(workspace, Templates());

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.NonSimpleReceiver));
        Assert.That(result.RemovedHolderFields, Is.Empty);
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("private Old _old"));
    }

    [Test]
    public async Task MissingTemplateEntry_RefusedWithTypeNamed()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller)));
        var templates = new Dictionary<string, string> { ["Other"] = "new Other({arg1})" };

        var result = await RetargetAsync(workspace, templates);

        var refused = result.Unresolved.Single(u => u.Reason == RetargetRefusalReason.MissingInitializerTemplate);
        Assert.That(refused.RelatedNames, Is.EquivalentTo(new[] { "Target" }));
    }

    [Test]
    public async Task PlaceholderOutOfRange_ThrowsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(SetupCaller)));
        var templates = new Dictionary<string, string>
        {
            ["Target"] = "new Target({arg9})",
            ["Other"] = "new Other({arg1})",
        };

        await Assert.ThrowsAsync<InvalidArgumentException>(async () => await RetargetAsync(workspace, templates));
    }

    [TestCase("LocalVariable", RetargetRefusalReason.HolderNotAField)]
    [TestCase("SubclassField", RetargetRefusalReason.HolderFieldTypeNotOldClass)]
    [TestCase("InheritedField", RetargetRefusalReason.HolderFieldDeclaredElsewhere)]
    [TestCase("AssignedInTwoPlaces", RetargetRefusalReason.HolderInitializationNotSupported)]
    [TestCase("NoInvocationInitializer", RetargetRefusalReason.HolderInitializationNotSupported)]
    [TestCase("SharedLine", RetargetRefusalReason.HolderLineShared)]
    public async Task UnsupportedHolder_IsRefusedWithItsShape(string shape, RetargetRefusalReason expected)
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(HolderCaller(shape))));

        var result = await RetargetAsync(workspace, Templates());

        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(expected));
        Assert.That(result.IntroducedFields, Is.Empty);
    }

    [TestCase("AssignedInMethod", false)]
    [TestCase("DeclarationInitialized", true)]
    public async Task IntroducedFieldModifiers_MirrorOldField(string shape, bool expectReadonly)
    {
        var caller = shape == "AssignedInMethod" ? SetupCaller : InlineCaller;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(caller)));

        var result = await RetargetAsync(workspace, Templates());

        var text = ChangedTextOf(result, workspace);
        var declaration = text.Split('\n').Single(line => line.Contains("Target _target"));
        Assert.That(declaration.Contains("readonly"), Is.EqualTo(expectReadonly), declaration);
        var errors = CompileErrors(text);
        Assert.That(errors, Is.Empty, "The rewritten code must compile with zero errors: " + string.Join(Environment.NewLine, errors));
    }

    [Test]
    public async Task SecondHolderViaLocal_IsNotRewrittenToPlannedField()
    {
        var program = Program(SecondHolderLocalCaller);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, program));

        var result = await RetargetAsync(workspace, Templates());

        var otherLine = LineOf(program, "other.M(2);");
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("other.M(2);"));
        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Retargeted.Select(site => site.Line), Does.Not.Contain(otherLine));
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Line, Is.EqualTo(otherLine));
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.HolderNotSupported));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { "_old" }));
    }

    [Test]
    public async Task SecondOldField_IsNotRewrittenToFirstFieldsEngine()
    {
        var program = Program(SecondOldFieldCaller);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, program));

        var result = await RetargetAsync(workspace, Templates());

        var secondLine = LineOf(program, "_old2.M(2);");
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("_old2.M(2);"));
        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Line, Is.EqualTo(secondLine));
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.HolderNotSupported));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { "_old" }));
        Assert.That(result.RemovedHolderFields.Select(field => field.FieldName), Does.Not.Contain("_old2"));
    }

    [Test]
    public async Task ThisQualifiedOtherHolder_IsNotRewritten()
    {
        var program = Program(ThisQualifiedOtherHolderCaller);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, program));

        var result = await RetargetAsync(workspace, Templates());

        var secondLine = LineOf(program, "this._old2.M(2);");
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("this._old2.M(2);"));
        Assert.That(result.Retargeted.Select(site => site.Line), Does.Not.Contain(secondLine));
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Line, Is.EqualTo(secondLine));
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.HolderNotSupported));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { "_old" }));
    }

    [Test]
    public async Task ThisQualifiedPlannedHolder_IsRewritten()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, Program(ThisQualifiedPlannedHolderCaller)));

        var result = await RetargetAsync(workspace, Templates());

        Assert.That(result.Retargeted.Count, Is.EqualTo(2));
        Assert.That(result.Unresolved, Is.Empty);
    }

    [Test]
    public async Task Fixup_FillsSite_WhenPlanBelongsToAnotherHolder()
    {
        var program = Program(SecondHolderLocalCaller);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, program));
        var fixups = new Dictionary<string, string>
        {
            [workspace.PathOf(ShapesFileName) + ":" + LineOf(program, "other.M(2);")] = "_fixup",
        };

        var result = await RetargetAsync(workspace, Templates(), fixups);

        Assert.That(ChangedTextOf(result, workspace), Does.Contain("_fixup.M(2);"));
        Assert.That(result.Retargeted.Count, Is.EqualTo(2));
        Assert.That(result.Unresolved, Is.Empty);
    }
}
