using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// ChangeSignature on a primary constructor (target = the type name) honours containerName and contextSnippet when several types share the name
/// (Q13: containerName means what it means for a declared constructor - the type and its containers). A containerName that does not hold a type
/// named with a primary constructor is NotFound. With neither narrowing argument a single type is edited as before.
/// </summary>
[TestFixture]
public class ChangeSignaturePrimaryConstructorTargetTests
{
    // Two nested types named Widget, each with a primary constructor, in one file. Outer2.Widget's line is unique by its tag parameter.
    private const string TwoWidgetsSource = """
        class Outer1
        {
            class Widget(int a) { public int A => a; }
        }
        class Outer2
        {
            class Widget(int a, string tag) { public int A => a; }
        }
        """;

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

    private void SetFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // Adds a defaulted bool parameter c after the existing a, targeting the type named Widget.
    private Task<ChangeSignatureResult> AddBoolToWidget(string filePath, string? containerName = null, string? contextSnippet = null) =>
        _changeSignatureEngine.ChangeSignatureAsync(filePath, "Widget",
            [new ExistingParameterSpec(0), new NewParameterSpec("c", "bool", "true")],
            contextSnippet: contextSnippet, containerName: containerName);

    // The text of one file after the change: its rewritten text when the engine changed it, else the original.
    private static string TextOf(ChangeSignatureResult result, string name, string original) =>
        result.Changes.FirstOrDefault(kv => kv.Key.ToString().Contains(name)).Value ?? original;

    // Primary-constructor parameter names of each type named Widget, keyed by the name of the type that holds it ("(file)" when top level).
    private static Dictionary<string, List<string>> WidgetParameterNamesByContainer(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(type => type.Identifier.Text == "Widget" && type.ParameterList != null)
            .ToDictionary(
                type => type.Parent is TypeDeclarationSyntax holder ? holder.Identifier.Text : "(file)",
                type => type.ParameterList!.Parameters.Select(parameter => parameter.Identifier.Text).ToList());
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    public async Task ChangeSignature_TwoTypesNamedWidget_ContainerNameEditsOnlyThatType()
    {
        SetFiles(("Widgets.cs", TwoWidgetsSource));
        var result = await AddBoolToWidget("Widgets.cs", containerName: "Outer2");

        Assert.That(result.Error, Is.Null, result.Error);
        var after = WidgetParameterNamesByContainer(TextOf(result, "Widgets.cs", TwoWidgetsSource));
        Assert.That(after["Outer1"], Is.EqualTo(new[] { "a" }), "The Widget outside the named container is unchanged");
        Assert.That(after["Outer2"], Is.EqualTo(new[] { "a", "c" }), "Only the Widget in the named container gains the parameter");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    public async Task ChangeSignature_ContainerNamingTypeWithoutWidget_ThrowsNotFound()
    {
        const string source = """
            class Widget(int a) { public int A => a; }
            class Plain { public int P; }
            """;
        SetFiles(("Widgets.cs", source));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => AddBoolToWidget("Widgets.cs", containerName: "Plain"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    public async Task ChangeSignature_ContextSnippetOnSecondWidget_EditsOnlyThatType()
    {
        SetFiles(("Widgets.cs", TwoWidgetsSource));
        var result = await AddBoolToWidget("Widgets.cs", contextSnippet: "class Widget(int a, string tag)");

        Assert.That(result.Error, Is.Null, result.Error);
        var after = WidgetParameterNamesByContainer(TextOf(result, "Widgets.cs", TwoWidgetsSource));
        Assert.That(after["Outer1"], Is.EqualTo(new[] { "a" }), "The Widget the snippet does not select is unchanged");
        Assert.That(after["Outer2"], Is.EqualTo(new[] { "a", "c" }), "The Widget the snippet selects gains the parameter");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    public async Task ChangeSignature_ContextSnippetMatchingNothing_ThrowsNotFound()
    {
        SetFiles(("Widgets.cs", TwoWidgetsSource));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => AddBoolToWidget("Widgets.cs", contextSnippet: "NoSuchSnippetAnywhere"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("ChangeSignatureResult")] // sentinel:auto-category
    public async Task ChangeSignature_SingleTypeWithoutContainerOrSnippet_EditsAsBefore()
    {
        const string source = """
            class Widget(int a) { public int A => a; }
            """;
        SetFiles(("Widget.cs", source));
        var result = await AddBoolToWidget("Widget.cs");

        Assert.That(result.Error, Is.Null, result.Error);
        var after = WidgetParameterNamesByContainer(TextOf(result, "Widget.cs", source));
        Assert.That(after["(file)"], Is.EqualTo(new[] { "a", "c" }));
    }
}
