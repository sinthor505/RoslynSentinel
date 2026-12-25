using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Replace and remove attribute tests (plan_resolver_write_residue Step 8, T8). Every case runs on the single route
/// (ReplaceAttributeAsync / RemoveAttributeAsync) and on the batch route (ApplyAttributeBatchAsync), so parity is checked.
/// Replace writes every attribute of newAttribute in the replaced one's place (Q6). Replace and remove read
/// existingAttribute as attribute text: brackets and the Attribute suffix are accepted, argument text narrows the match
/// (Q8, Q25). Remove keeps removing every same-named attribute unless argument text narrows it (Q7). Both routes return
/// one typed RemovedAttribute row per removed attribute; the service words the report. Assertions use codes, attribute
/// names, rows and resulting attribute order, never message text.
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class AttributeReplaceRemoveTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private AttributeEditEngine _attributeEditEngine = null!;

    private const string OldRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Old]
            public void Run() { }
        }
        """;

    private const string OldKeepRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Old, Keep]
            public void Run() { }
        }
        """;

    private const string ObsoleteRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Obsolete]
            public void Run() { }
        }
        """;

    private const string DuplicateRunSource = """
        using System;
        using System.Diagnostics;

        public class Api
        {
            [Obsolete("a")]
            [Obsolete("b")]
            public void Run() { }
        }
        """;

    private const string TwoTargetSource = """
        using System;

        public class Api
        {
            [Obsolete]
            public void Run() { }

            [Serializable]
            public void Walk() { }
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _attributeEditEngine = provider.GetRequiredService<AttributeEditEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Api.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static string SingleAttributeRunSource(string attributeText) =>
        "using System;\npublic class Api\n{\n    [" + attributeText + "]\n    public void Run() { }\n}\n";

    private static List<AttributeListSyntax> RunAttributeLists(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Run");
        return method.AttributeLists.ToList();
    }

    private static List<string> RunAttributeNames(string text) =>
        RunAttributeLists(text).SelectMany(l => l.Attributes).Select(a => a.Name.ToString()).ToList();

    private static List<string> RunAttributeTexts(string text) =>
        RunAttributeLists(text).SelectMany(l => l.Attributes).Select(a => a.ToString().Trim()).ToList();

    private static List<string> AllAttributeNames(string text) =>
        CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<AttributeSyntax>().Select(a => a.Name.ToString()).ToList();


    private async Task<DocumentEditResult> ReplaceSingleAsync(string existing, string newAttribute) =>
        await _attributeEditEngine.ReplaceAttributeAsync("Api.cs", "Run", existing, newAttribute);

    private async Task<DocumentEditResult> ReplaceBatchAsync(string existing, string newAttribute) =>
        (await _attributeEditEngine.ApplyAttributeBatchAsync(
            "Api.cs",
            [new(0, "Run", existing, AttributeModifyAction.replace, newAttribute, null, null, null)])).Edit;

    private async Task<AttributeRemovalResult> RemovalSingleAsync(string attribute) =>
        await _attributeEditEngine.RemoveAttributeAsync("Api.cs", "Run", attribute);

    private async Task<AttributeRemovalResult> RemovalBatchAsync(string attribute) =>
        await _attributeEditEngine.ApplyAttributeBatchAsync(
            "Api.cs",
            [new(0, "Run", attribute, AttributeModifyAction.remove, null, null, null, null)]);

    private async Task<DocumentEditResult> RemoveSingleAsync(string attribute) => (await RemovalSingleAsync(attribute)).Edit;

    private async Task<DocumentEditResult> RemoveBatchAsync(string attribute) => (await RemovalBatchAsync(attribute)).Edit;

    // ---- Replace: several attributes in newAttribute (Q6) ----

    // RED before Step 8: the single route writes only the first attribute of newAttribute.
    [TestCase("A, B")]
    [TestCase("[A][B]")]
    public async Task ReplaceAttribute_SingleRoute_NewAttributeWithSeveralAttributes_WritesAllInPlace(string newAttribute)
    {
        SetSource(OldKeepRunSource);

        var result = await ReplaceSingleAsync("Old", newAttribute);

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "A", "B", "Keep" }));
    }

    // RED before Step 8: the batch route takes only the first list and the first attribute of newAttribute.
    [TestCase("A, B")]
    [TestCase("[A][B]")]
    public async Task ReplaceAttribute_BatchRoute_NewAttributeWithSeveralAttributes_WritesAllInPlace(string newAttribute)
    {
        SetSource(OldKeepRunSource);

        var result = await ReplaceBatchAsync("Old", newAttribute);

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "A", "B", "Keep" }));
    }

    // GREEN: a lone attribute replaced by a lone new attribute, on both routes.
    [Test]
    public async Task ReplaceAttribute_SingleRoute_LoneAttributeForLoneNew_Replaces()
    {
        SetSource(ObsoleteRunSource);

        var result = await ReplaceSingleAsync("Obsolete", "Serializable");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Serializable" }));
    }

    [Test]
    public async Task ReplaceAttribute_BatchRoute_LoneAttributeForLoneNew_Replaces()
    {
        SetSource(ObsoleteRunSource);

        var result = await ReplaceBatchAsync("Obsolete", "Serializable");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Serializable" }));
    }

    // ---- Replace: duplicate same-named attributes (Q7) ----

    // RED before Step 8: the single route replaces the first same-named attribute instead of reporting Ambiguous.
    [Test]
    public async Task ReplaceAttribute_SingleRoute_DuplicateNameWithoutArguments_IsAmbiguous()
    {
        SetSource(DuplicateRunSource);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await ReplaceSingleAsync("Obsolete", "Serializable"));

        ErrorAssert.Is(ex, FailureCode.Ambiguous);
    }

    // RED before Step 8: the batch route replaces the first same-named attribute instead of reporting Ambiguous.
    [Test]
    public async Task ReplaceAttribute_BatchRoute_DuplicateNameWithoutArguments_IsAmbiguous()
    {
        SetSource(DuplicateRunSource);

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () => await ReplaceBatchAsync("Obsolete", "Serializable"));

        ErrorAssert.Is(ex, FailureCode.Ambiguous);
        Assert.That(ex.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    // RED before Step 8: argument text is not read by the replace path, so it matches nothing today.
    [Test]
    public async Task ReplaceAttribute_SingleRoute_DuplicateNameWithArguments_ReplacesOnlyThatOne()
    {
        SetSource(DuplicateRunSource);

        var result = await ReplaceSingleAsync("Obsolete(\"b\")", "Obsolete(\"c\")");

        Assert.That(RunAttributeTexts(result.UpdatedText), Is.EqualTo(new[] { "Obsolete(\"a\")", "Obsolete(\"c\")" }));
    }

    // RED before Step 8: argument text is not read by the batch replace path, so it matches nothing today.
    [Test]
    public async Task ReplaceAttribute_BatchRoute_DuplicateNameWithArguments_ReplacesOnlyThatOne()
    {
        SetSource(DuplicateRunSource);

        var result = await ReplaceBatchAsync("Obsolete(\"b\")", "Obsolete(\"c\")");

        Assert.That(RunAttributeTexts(result.UpdatedText), Is.EqualTo(new[] { "Obsolete(\"a\")", "Obsolete(\"c\")" }));
    }

    // GREEN: argument text that matches nothing fails with the not-found code on the single route.
    [Test]
    public async Task ReplaceAttribute_SingleRoute_ArgumentsMatchNothing_ThrowsNotFound()
    {
        SetSource(DuplicateRunSource);

        var ex = await Assert.CatchAsync<SentinelException>(async () => await ReplaceSingleAsync("Obsolete(\"zzz\")", "Serializable"));

        ErrorAssert.Is(ex, FailureCode.NotFound);
    }

    // GREEN: argument text that matches nothing fails with the batch failure code the batch route gives today.
    [Test]
    public async Task ReplaceAttribute_BatchRoute_ArgumentsMatchNothing_ThrowsInvalidArgument()
    {
        SetSource(DuplicateRunSource);

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () => await ReplaceBatchAsync("Obsolete(\"zzz\")", "Serializable"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    // ---- Replace: existingAttribute forms (Q8, Q25) ----

    // RED before Step 8: the replace path compares the whole existingAttribute text with the attribute name.
    [TestCase("Obsolete", "[Obsolete]")]
    [TestCase("Obsolete", "ObsoleteAttribute")]
    [TestCase("ObsoleteAttribute", "Obsolete")]
    public async Task ReplaceAttribute_SingleRoute_BracketedOrSuffixedExisting_Matches(string targetAttribute, string existingAttribute)
    {
        SetSource(SingleAttributeRunSource(targetAttribute));

        var result = await ReplaceSingleAsync(existingAttribute, "Serializable");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Serializable" }));
    }

    // RED before Step 8: the batch replace path compares the whole existingAttribute text with the attribute name.
    [TestCase("Obsolete", "[Obsolete]")]
    [TestCase("Obsolete", "ObsoleteAttribute")]
    [TestCase("ObsoleteAttribute", "Obsolete")]
    public async Task ReplaceAttribute_BatchRoute_BracketedOrSuffixedExisting_Matches(string targetAttribute, string existingAttribute)
    {
        SetSource(SingleAttributeRunSource(targetAttribute));

        var result = await ReplaceBatchAsync(existingAttribute, "Serializable");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.EqualTo(new[] { "Serializable" }));
    }

    // ---- Remove: existingAttribute forms (Q8) ----

    // GREEN: the remove path already accepts the Attribute suffix in either direction.
    [TestCase("Obsolete", "ObsoleteAttribute")]
    [TestCase("ObsoleteAttribute", "Obsolete")]
    public async Task RemoveAttribute_SingleRoute_SuffixedExisting_Removes(string targetAttribute, string existingAttribute)
    {
        SetSource(SingleAttributeRunSource(targetAttribute));

        var result = await RemoveSingleAsync(existingAttribute);

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    [TestCase("Obsolete", "ObsoleteAttribute")]
    [TestCase("ObsoleteAttribute", "Obsolete")]
    public async Task RemoveAttribute_BatchRoute_SuffixedExisting_Removes(string targetAttribute, string existingAttribute)
    {
        SetSource(SingleAttributeRunSource(targetAttribute));

        var result = await RemoveBatchAsync(existingAttribute);

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    // RED before Step 8: the remove path compares the whole existingAttribute text with the attribute name.
    [Test]
    public async Task RemoveAttribute_SingleRoute_BracketedExisting_Removes()
    {
        SetSource(ObsoleteRunSource);

        var result = await RemoveSingleAsync("[Obsolete]");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    // RED before Step 8: the batch remove path compares the whole existingAttribute text, so nothing is removed.
    [Test]
    public async Task RemoveAttribute_BatchRoute_BracketedExisting_Removes()
    {
        SetSource(ObsoleteRunSource);

        var result = await RemoveBatchAsync("[Obsolete]");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    // ---- Remove: duplicate same-named attributes (Q7) ----

    // GREEN: a plain name removes every same-named attribute on the single route.
    [Test]
    public async Task RemoveAttribute_SingleRoute_DuplicateNameWithoutArguments_RemovesBoth()
    {
        SetSource(DuplicateRunSource);

        var result = await RemoveSingleAsync("Obsolete");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    // GREEN: a plain name removes every same-named attribute on the batch route.
    [Test]
    public async Task RemoveAttribute_BatchRoute_DuplicateNameWithoutArguments_RemovesBoth()
    {
        SetSource(DuplicateRunSource);

        var result = await RemoveBatchAsync("Obsolete");

        Assert.That(RunAttributeNames(result.UpdatedText), Is.Empty);
    }

    // RED before Step 8: argument text does not narrow the remove, so both attributes go.
    [Test]
    public async Task RemoveAttribute_SingleRoute_DuplicateNameWithArguments_RemovesOnlyThatOne()
    {
        SetSource(DuplicateRunSource);

        var result = await RemoveSingleAsync("Obsolete(\"b\")");

        Assert.That(RunAttributeTexts(result.UpdatedText), Is.EqualTo(new[] { "Obsolete(\"a\")" }));
    }

    // RED before Step 8: argument text on the batch remove matches nothing today, so nothing is removed.
    [Test]
    public async Task RemoveAttribute_BatchRoute_DuplicateNameWithArguments_RemovesOnlyThatOne()
    {
        SetSource(DuplicateRunSource);

        var result = await RemoveBatchAsync("Obsolete(\"b\")");

        Assert.That(RunAttributeTexts(result.UpdatedText), Is.EqualTo(new[] { "Obsolete(\"a\")" }));
    }

    // ---- Remove: typed removed-attribute rows, one per removed attribute ----

    [Test]
    public async Task RemoveAttribute_SingleRoute_OneAttribute_ReturnsOneRow()
    {
        SetSource(ObsoleteRunSource);

        var result = await RemovalSingleAsync("Obsolete");

        Assert.That(result.Removed, Is.EqualTo(new[] { new RemovedAttribute("Run", "Obsolete", "Obsolete") }));
    }

    [Test]
    public async Task RemoveAttribute_SingleRoute_TwoSameNamed_ReturnsOneRowEach()
    {
        SetSource(DuplicateRunSource);

        var result = await RemovalSingleAsync("Obsolete");

        Assert.That(result.Removed, Is.EqualTo(new[]
        {
            new RemovedAttribute("Run", "Obsolete", "Obsolete(\"a\")"),
            new RemovedAttribute("Run", "Obsolete", "Obsolete(\"b\")"),
        }));
    }

    [Test]
    public async Task RemoveAttribute_BatchRoute_OneAttribute_ReturnsOneRow()
    {
        SetSource(ObsoleteRunSource);

        var result = await RemovalBatchAsync("Obsolete");

        Assert.That(result.Removed, Is.EqualTo(new[] { new RemovedAttribute("Run", "Obsolete", "Obsolete") }));
    }

    [Test]
    public async Task RemoveAttribute_BatchRoute_TwoSameNamed_ReturnsOneRowEach()
    {
        SetSource(DuplicateRunSource);

        var result = await RemovalBatchAsync("Obsolete");

        Assert.That(result.Removed, Is.EqualTo(new[]
        {
            new RemovedAttribute("Run", "Obsolete", "Obsolete(\"a\")"),
            new RemovedAttribute("Run", "Obsolete", "Obsolete(\"b\")"),
        }));
    }

    [Test]
    public async Task ApplyAttributeBatch_RemoveTwoNames_ReturnsRowPerTarget()
    {
        SetSource(TwoTargetSource);

        var result = await _attributeEditEngine.ApplyAttributeBatchAsync(
            "Api.cs",
            [
                new(0, "Run", "Obsolete", AttributeModifyAction.remove, null, null, null, null),
                new(1, "Walk", "Serializable", AttributeModifyAction.remove, null, null, null, null),
            ]);

        Assert.That(AllAttributeNames(result.Edit.UpdatedText), Is.Empty);
        Assert.That(result.Removed, Is.EqualTo(new[]
        {
            new RemovedAttribute("Run", "Obsolete", "Obsolete"),
            new RemovedAttribute("Walk", "Serializable", "Serializable"),
        }));
    }

    // GREEN: no match on the single route is the not-found failure, so there is no result to report on.
    [Test]
    public async Task RemoveAttribute_SingleRoute_NoMatch_ThrowsNotFound()
    {
        SetSource(ObsoleteRunSource);

        var ex = await Assert.CatchAsync<SentinelException>(async () => await RemoveSingleAsync("Serializable"));

        ErrorAssert.Is(ex, FailureCode.NotFound);
    }

    // GREEN guard: a batch remove that matches nothing returns no rows and applies nothing.
    // NOT-SURE: today the batch remove with no match returns without a failure (no NotFound); whether it should throw is a design question.
    [Test]
    public async Task ApplyAttributeBatch_RemoveNoMatch_ReportsNothing()
    {
        SetSource(ObsoleteRunSource);

        var result = await RemovalBatchAsync("Serializable");

        Assert.That(result.Removed, Is.Empty);
        Assert.That(result.Edit.AppliedEditIndexes, Is.Empty);
    }
}
