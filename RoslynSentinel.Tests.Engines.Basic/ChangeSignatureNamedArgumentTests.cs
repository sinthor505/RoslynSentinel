using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// ChangeSignature call-site rewrite: an omitted optional argument stays omitted and the arguments after the gap are written named
/// (a named argument stays named), and a new parameter that ends up optional in the declaration is not written into the call sites at
/// all, so a call that already compiles is left byte for byte as written. A new parameter that ends up required (a later required
/// parameter, or a wrapper) is still filled at every call site. A params argument cannot be named, so a call that passes one keeps
/// the old materialization of the omitted slots before it. Each case asserts the exact rewritten call and that the rewritten files compile.
/// </summary>
[TestFixture]
public class ChangeSignatureNamedArgumentTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SignatureEditEngine _signatureEditEngine = null!;
    private ChangeSignatureEngine _changeSignatureEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<SignatureEditEngine>(_workspaceManager);
        _changeSignatureEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<ChangeSignatureEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Task<ChangeSignatureResult> Change(string filePath, string methodName, params SignatureParameterSpec[] parameters) =>
        _changeSignatureEngine.ChangeSignatureAsync(filePath, methodName, parameters);

    private Task<ChangeSignatureResult> KeepWrapper(string filePath, string methodName, params SignatureParameterSpec[] parameters) =>
        _changeSignatureEngine.ChangeSignatureAsync(filePath, methodName, parameters, oldSignature: ChangeSignatureOldSignature.keepAsDeprecatedWrapper);

    private void SetFiles(params (string Name, string Content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    private static bool HasChange(ChangeSignatureResult result, string fileName) =>
        result.Changes.Keys.Any(key => key.ToString().Contains(fileName));

    private static string ChangedText(ChangeSignatureResult result, string fileName) =>
        result.Changes.First(change => change.Key.ToString().Contains(fileName)).Value;

    // Every file as it reads after the change: the rewritten text where the change wrote one, the original otherwise.
    private static string[] FinalTexts(ChangeSignatureResult result, params (string Name, string Content)[] originals) =>
        originals.Select(file => HasChange(result, file.Name) ? ChangedText(result, file.Name) : file.Content).ToArray();

    private static void AssertCompiles(params string[] texts)
    {
        var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Collections.dll", "System.Linq.dll" }
            .Select(assembly => (MetadataReference)MetadataReference.CreateFromFile(Path.Combine(frameworkDir, assembly)))
            .ToList();
        var trees = texts.Select((text, index) => CSharpSyntaxTree.ParseText(text, path: $"File{index}.cs")).ToList();
        var compilation = CSharpCompilation.Create("ChangeSignatureNamedArgumentProof", trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(errors, Is.Empty, "The rewritten code must compile with zero errors: " + string.Join(Environment.NewLine, errors));
    }

    private const string WidgetSource = @"public class Widget
{
    public Widget(int a, int b, string c = null, string d = null, string e = null, string f = null, string loopLatch = null, string g = null, string h = null, string i = null) { }
}";

    private const string WidgetCallerSource = @"public class WidgetCaller
{
    public Widget Make(string latch) => new Widget(1, 2, loopLatch: latch);
}";

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task AppendOptionalParameter_CallerWithNamedArgument_IsNotRewritten()
    {
        SetFiles(("Widget.cs", WidgetSource), ("WidgetCaller.cs", WidgetCallerSource));
        var specs = Enumerable.Range(0, 10).Select(index => (SignatureParameterSpec)new ExistingParameterSpec(index))
            .Append(new NewParameterSpec("dryRun", "bool", "false")).ToArray();

        var result = await Change("Widget.cs", "Widget", specs);

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(HasChange(result, "WidgetCaller.cs"), Is.False, "The call omits the new optional parameter and keeps its named argument: nothing to rewrite");
        Assert.That(ChangedText(result, "Widget.cs"), Does.Contain("string i = null, bool dryRun = false)"), "The declaration gains the optional parameter");
        AssertCompiles(FinalTexts(result, ("Widget.cs", WidgetSource), ("WidgetCaller.cs", WidgetCallerSource)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task AppendOptionalParameter_PositionalCallers_AreNotRewritten()
    {
        const string calculator = "public class Calculator { public int Add(int a, int b) => a + b; }";
        const string caller = "public class Caller { public int Run(Calculator calc) => calc.Add(1, 2) + calc.Add(3, 4); }";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        var result = await Change("Calculator.cs", "Add", new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("round", "bool", "false"));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(HasChange(result, "Caller.cs"), Is.False, "Positional callers that omit the new optional parameter keep compiling untouched");
        Assert.That(ChangedText(result, "Calculator.cs"), Does.Contain("Add(int a, int b, bool round = false)"));
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task Reorder_OmittedOptionalArgument_StaysOmitted_LaterArgumentsAreNamed()
    {
        const string calculator = "public class Calculator { public int Add(int a = 0, int b = 0, int c = 0) => a + b + c; }";
        const string caller = @"public class Caller
{
    public int Run(Calculator calc)
    {
        var x = calc.Add(1, 2);
        var y = calc.Add(1, b: 2);
        var z = calc.Add(1, 2, c: 3);
        var w = calc.Add(b: 2);
        return x + y + z + w;
    }
}";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        // [a, b, c] -> [c, a, b]: c moves to the front and every call omits it or names it.
        var result = await Change("Calculator.cs", "Add", new ExistingParameterSpec(2), new ExistingParameterSpec(0), new ExistingParameterSpec(1));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        var after = ChangedText(result, "Caller.cs");
        Assert.That(after, Does.Contain("var x = calc.Add(a: 1, b: 2);"), "The omitted c stays omitted; the arguments after the gap are named");
        Assert.That(after, Does.Contain("var y = calc.Add(a: 1, b: 2);"), "A named argument stays named and the positional one before it is named too");
        Assert.That(after, Does.Contain("var z = calc.Add(c: 3, 1, 2);"), "c is named and now first, so the positional arguments after it keep their places");
        Assert.That(after, Does.Contain("var w = calc.Add(b: 2);"), "A call that already binds as written is not touched");
        Assert.That(after, Does.Not.Contain("Add(0"), "No omitted default is materialized");
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task InsertOptionalParameterInTheMiddle_CallerNamingLaterParameter_IsNotRewritten()
    {
        const string runner = "public class Runner { public int Run(int a, int x = 0, int y = 0) => a + x + y; }";
        const string caller = @"public class Caller
{
    public int Go(Runner r)
    {
        var p = r.Run(1, y: 5);
        var q = r.Run(1, 2);
        var s = r.Run(1);
        return p + q + s;
    }
}";
        SetFiles(("Runner.cs", runner), ("Caller.cs", caller));

        var result = await Change("Runner.cs", "Run", new ExistingParameterSpec(0), new NewParameterSpec("z", "bool", "false"), new ExistingParameterSpec(1), new ExistingParameterSpec(2));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Runner.cs"), Does.Contain("Run(int a, bool z = false, int x = 0, int y = 0)"));
        var after = ChangedText(result, "Caller.cs");
        Assert.That(after, Does.Contain("var p = r.Run(1, y: 5);"), "A caller that named the later parameter is unchanged");
        Assert.That(after, Does.Contain("var s = r.Run(1);"), "A caller that passes nothing after a is unchanged");
        Assert.That(after, Does.Contain("var q = r.Run(1, x: 2);"), "The positional 2 would now bind to z, so it is named x; the new parameter is still not written");
        AssertCompiles(FinalTexts(result, ("Runner.cs", runner), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task InsertParameterBeforeRequiredOne_NewParameterIsRequired_IsFilledPositionally()
    {
        const string calculator = "public class Calculator { public int Add(int a, int b) => a + b; }";
        const string caller = "public class Caller { public int Run(Calculator calc) => calc.Add(1, 2); }";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        // b is required, so a new parameter in front of it cannot be optional: the declaration has no default for it and every call passes the value.
        var result = await Change("Calculator.cs", "Add", new ExistingParameterSpec(0), new NewParameterSpec("scale", "int", "10"), new ExistingParameterSpec(1));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        var declaration = ChangedText(result, "Calculator.cs");
        Assert.That(declaration, Does.Contain("int scale,"));
        Assert.That(declaration, Does.Not.Contain("scale ="), "A required new parameter carries no default");
        Assert.That(ChangedText(result, "Caller.cs"), Does.Contain("calc.Add(1, 10, 2)"), "The required new parameter is filled with its defaultValue, positionally (no gap)");
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task KeepWrapper_NewParameterIsStillFilledAtMigratedCallSites()
    {
        const string calculator = "public class Calculator { public int Add(int a, int b) => a + b; }";
        const string caller = "public class Caller { public int Run(Calculator calc) => calc.Add(1, 2); }";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        // A wrapper declares every new parameter required (an optional one would compete with the wrapper for old-shaped calls), so the call is migrated with the value.
        var result = await KeepWrapper("Calculator.cs", "Add", new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("round", "bool", "false"));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Caller.cs"), Does.Contain("calc.Add(1, 2, false)"));
        Assert.That(result.MigratedCallSites, Has.Some.Matches<RewrittenCallSite>(site => site.NewText.Contains("Add(1, 2, false)")), "The migrated-call description shows the filled argument");
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task KeepWrapper_NamedArgument_IsShownNamedInTheMigratedCallDescription()
    {
        const string calculator = "public class Calculator { public int Add(int a, int b = 0, int c = 0) => a + b + c; }";
        const string caller = "public class Caller { public int Run(Calculator calc) => calc.Add(1, c: 3); }";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        // In wrapper mode the new member drops the defaults in front of the required new parameter, so the call passes b explicitly; c was named and stays named.
        var result = await KeepWrapper("Calculator.cs", "Add", new ExistingParameterSpec(0), new ExistingParameterSpec(1), new ExistingParameterSpec(2), new NewParameterSpec("round", "bool", "false"));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Caller.cs"), Does.Contain("calc.Add(1, 0, c: 3, false)"));
        Assert.That(result.MigratedCallSites, Has.Some.Matches<RewrittenCallSite>(site => site.NewText.Contains("Add(1, 0, c: 3, false)")), "The description shows the named argument as written");
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task Reorder_InArgumentAfterGap_KeepsItsKeywordAndGainsTheName()
    {
        const string prober = "public class Prober { public int M(int a = 0, in int b = 0, int c = 0) => a + b + c; }";
        const string caller = "public class Caller { public int Go(Prober p) { int v = 5; return p.M(1, in v); } }";
        SetFiles(("Prober.cs", prober), ("Caller.cs", caller));

        // [a, b, c] -> [a, c, b]: the call omits c, so the in argument for b follows a gap.
        var result = await Change("Prober.cs", "M", new ExistingParameterSpec(0), new ExistingParameterSpec(2), new ExistingParameterSpec(1));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Caller.cs"), Does.Contain("p.M(1, b: in v)"), "The in keyword is kept and the argument after the gap is named");
        AssertCompiles(FinalTexts(result, ("Prober.cs", prober), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task InsertOptionalParameterBeforeParams_ParamsCall_MaterializesTheOmittedSlot()
    {
        const string totals = "public class Totals { public int Total(int seed, int step = 1, params int[] values) => seed + step + values.Length; }";
        const string caller = @"public class Caller
{
    public int Go(Totals t)
    {
        var a = t.Total(0, 5, 1, 2);
        var b = t.Total(0, 5, new[] { 1, 2 });
        var c = t.Total(0);
        return a + b + c;
    }
}";
        SetFiles(("Totals.cs", totals), ("Caller.cs", caller));

        // The new label is optional (params in front of nothing does not make it required), but a params argument cannot be named: the calls that pass one
        // keep the old materialization of the omitted slot; the call that passes none omits it.
        var result = await Change("Totals.cs", "Total", new ExistingParameterSpec(0), new ExistingParameterSpec(1), new NewParameterSpec("label", "string", "\"x\""), new ExistingParameterSpec(2));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Totals.cs"), Does.Contain("string label = \"x\", params int[] values"));
        var after = ChangedText(result, "Caller.cs");
        Assert.That(after, Does.Contain("var a = t.Total(0, 5, \"x\", 1, 2);"), "The expanded params arguments follow the materialized label");
        Assert.That(after, Does.Contain("var b = t.Total(0, 5, \"x\", new[] { 1, 2 });"), "The array form is positional too");
        Assert.That(after, Does.Contain("var c = t.Total(0);"), "A call without a params argument omits the new optional parameter");
        AssertCompiles(FinalTexts(result, ("Totals.cs", totals), ("Caller.cs", caller)));
    }

    [Test]
    [Category("BasicRefactoringEngine")]
    [Category("ChangeSignatureResult")]
    public async Task Reorder_OptionalParameterMovesInFrontOfRequiredOnes_BecomesRequiredAndEveryCallPassesIt()
    {
        const string calculator = "public class Calculator { public int Add(int a, int b, int c = 0) => a + b + c; }";
        const string caller = @"public class Caller
{
    public int Run(Calculator calc)
    {
        var x = calc.Add(1, 2);
        var y = calc.Add(1, 2, 3);
        var z = calc.Add(1, 2, c: 3);
        return x + y + z;
    }
}";
        SetFiles(("Calculator.cs", calculator), ("Caller.cs", caller));

        // [a, b, c = 0] -> [c, a, b]: an optional parameter in front of required ones is CS1737, so c loses its default and the call that omitted it passes the old default.
        var result = await Change("Calculator.cs", "Add", new ExistingParameterSpec(2), new ExistingParameterSpec(0), new ExistingParameterSpec(1));

        Assert.That(result.Error, Is.Null, result.Error);
        Assert.That(result.SkippedCallSites, Is.Empty);
        Assert.That(ChangedText(result, "Calculator.cs"), Does.Contain("Add(int c, int a, int b)"), "c is required in the new declaration");
        var after = ChangedText(result, "Caller.cs");
        Assert.That(after, Does.Contain("var x = calc.Add(0, 1, 2);"), "The omitted c is materialized with its original default");
        Assert.That(after, Does.Contain("var y = calc.Add(3, 1, 2);"));
        Assert.That(after, Does.Contain("var z = calc.Add(c: 3, 1, 2);"), "A named argument stays named");
        AssertCompiles(FinalTexts(result, ("Calculator.cs", calculator), ("Caller.cs", caller)));
    }
}
