using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;

#pragma warning disable CS8618

using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Tests for the new code-editing engine methods in BasicRefactoringEngine:
/// AddMemberAsync (record/struct support), AddUsingDirectiveAsync, ModifyEnumAsync,
/// InsertMemberAfterAsync, InsertMemberBeforeAsync, AddAttributeAsync, AddBaseTypeAsync.
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")] // sentinel:auto-category
public class MemberRefactoringTests
{
    private IWorkspaceManager _workspaceManager;
    private SignatureEditEngine _signatureEditEngine;
    private AttributeEditEngine _attributeEditEngine;
    private EnumMemberEditEngine _enumMemberEditEngine;
    private ModifierEditEngine _modifierEditEngine;
    private BaseTypeEditEngine _baseTypeEditEngine;
    private MemberEditEngine _memberEditEngine;
    private BasicRefactoringEngine _basicRefactoringEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;

    private const string GenericSource = """
        namespace TestProj;

        public class EngineResultWrapper<T>
        {
            public T? Value { get; set; }
        }

        public class PairWrapper<TKey, TValue>
        {
            public TKey? Key { get; set; }
        }

        public class PlainType
        {
            public int Count { get; set; }
        }
        """;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        _symbolNavigationEngine = provider.GetRequiredService<SymbolNavigationEngine>();
        _basicRefactoringEngine = provider.GetRequiredService<BasicRefactoringEngine>();
        _signatureEditEngine = provider.GetRequiredService<SignatureEditEngine>();
        _attributeEditEngine = provider.GetRequiredService<AttributeEditEngine>();
        _enumMemberEditEngine = provider.GetRequiredService<EnumMemberEditEngine>();
        _modifierEditEngine = provider.GetRequiredService<ModifierEditEngine>();
        _baseTypeEditEngine = provider.GetRequiredService<BaseTypeEditEngine>();
        _memberEditEngine = provider.GetRequiredService<MemberEditEngine>();

        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Wrappers.cs", GenericSource)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private async Task<string> CurrentTextAsync(string fileName)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == fileName);
        return (await document.GetTextAsync()).ToString();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════
    // AddMemberAsync -> record and struct support
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddMember_ToRecord_InsertsMethod()
    {
        SetSource(@"
public record Person(string Name, int Age);
", "Person.cs");

        var result = await _memberEditEngine.AddMembersAsync("Person.cs", "Person", "public string Greet() => $\"Hello {Name}\";");

        Assert.That(result.UpdatedText, Does.Contain("Greet"), "Method should be added to record.");
        Assert.That(result.UpdatedText, Does.Contain("Person"), "Record declaration should still be present.");
    }

    [Test]
    public async Task AddMember_ToStruct_InsertsMethod()
    {
        SetSource(@"
public struct Point
{
    public int X;
    public int Y;
}
", "Point.cs");

        var result = await _memberEditEngine.AddMembersAsync("Point.cs", "Point", "public double Length() => Math.Sqrt(X * X + Y * Y);");

        Assert.That(result.UpdatedText, Does.Contain("Length"), "Method should be added to struct.");
        Assert.That(result.UpdatedText, Does.Contain("Point"), "Struct declaration should still be present.");
    }

    [Test]
    public async Task AddMember_ToClass_StillWorks()
    {
        SetSource(@"
public class Animal
{
    public string Name { get; set; }
}
", "Animal.cs");

        var result = await _memberEditEngine.AddMembersAsync("Animal.cs", "Animal", "public string Speak() => \"...\";");

        Assert.That(result.UpdatedText, Does.Contain("Speak"), "Method should be added to class.");
    }
    [Test]
    public async Task AddMember_AppendsWithBlankLineAndDoesNotReformatSiblings()
    {
        const string source = """

        public class Calc
        {
            public int First() => 1;

            public int Second() => 2;
        }

        """;
        SetSource(source, "Calc.cs");

        var result = await _memberEditEngine.AddMembersAsync("Calc.cs", "Calc", "public int Third() => 3;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public int Third() => 3;"));

        Assert.That(result.UpdatedText, Does.Contain("public int First() => 1;\r\n\r\n    public int Second")
            .Or.Contain("public int First() => 1;\n\n    public int Second"),
            "Blank line between untouched siblings First and Second must survive unchanged - appending a " +
            "new member must not reformat the whole container.");

        var secondIdx = result.UpdatedText.IndexOf("public int Second()", StringComparison.Ordinal);
        var thirdIdx = result.UpdatedText.IndexOf("public int Third()", StringComparison.Ordinal);
        Assert.That(thirdIdx, Is.GreaterThan(secondIdx));

        var betweenSecondAndThird = result.UpdatedText.Substring(secondIdx, thirdIdx - secondIdx);
        Assert.That(betweenSecondAndThird, Does.Contain("\n\n").Or.Contain("\r\n\r\n"),
            "A blank line must separate the newly appended member from the preceding sibling (Second) - " +
            "this is the exact defect from docs/current/blockers/blocking_error_member_replace_strips_blank_line_between_adjacent_members.md.");
    }
    [Test]
    public async Task AddMember_ToEnum_ThrowsTargetIneligible()
    {
        SetSource(@"
public enum ToolScope
{
    file, project, solution
}
", "ToolScope.cs");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.AddMembersAsync("ToolScope.cs", "ToolScope", "reproScratchMarker");
        });

        Assert.That(ex!.Message, Does.Contain("Cannot add a member to enum"), "Enum containers must be rejected loudly, not silently returned unchanged.");
        Assert.That(ex.Message, Does.Contain("ModifyEnum"), "The exception should point at the enum-shaped tool.");
    }

    [Test]
    public async Task ReplaceMember_ClassTargetWithStructSource_ThrowsTargetIneligibleAndWritesNothing()
    {
        SetSource(@"
public class Plain
{
    public int Value => 1;
}
", "Plain.cs");
        var before = await CurrentTextAsync("Plain.cs");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("Plain.cs", "Plain", "public struct Plain { }");
        });

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(await CurrentTextAsync("Plain.cs"), Is.EqualTo(before));
    }

    [TestCase("private int _limit;", "_limit")]
    [TestCase("public event System.EventHandler Changed;", "Changed")]
    public async Task RemoveMember_FieldReferencedOnlyByDocCref_ThrowsTargetIneligibleAndWritesNothing(string declaration, string name)
    {
        SetSource($"public class Holder\n{{\n    {declaration}\n\n    /// <summary>See <see cref=\"{name}\"/>.</summary>\n    public void Run() {{ }}\n}}\n", "Holder.cs");
        var before = await CurrentTextAsync("Holder.cs");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync("Holder.cs", name);
        });

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(await CurrentTextAsync("Holder.cs"), Is.EqualTo(before));
    }

    // ══════════════════════════════════════════════════════════════
    // Enum member support: AddEnumMemberAsync / RemoveEnumMemberAsync /
    // ReplaceEnumMemberAsync / IsEnumContainerAsync / TryGetEnumMemberContainerNameAsync /
    // GetContainerMembersAsync(enum) -> all delegate to the pre-existing ModifyEnumAsync.
    // ══════════════════════════════════════════════════════════════

    private const string ToolScopeEnumSource = @"
public enum ToolScope
{
    file, project, solution
}
";

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task IsEnumContainer_OnEnum_ReturnsTrue()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");
        Assert.That(await _symbolNavigationEngine.IsEnumContainerAsync("ToolScope.cs", "ToolScope"), Is.True);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task IsEnumContainer_OnClass_ReturnsFalse()
    {
        SetSource("public class Widget { }", "Widget.cs");
        Assert.That(await _symbolNavigationEngine.IsEnumContainerAsync("Widget.cs", "Widget"), Is.False);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task IsEnumContainer_NotFound_ReturnsFalse()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");
        Assert.That(await _symbolNavigationEngine.IsEnumContainerAsync("ToolScope.cs", "NoSuchType"), Is.False);
    }

    [Test]
    [Category("ContainerMemberInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetContainerMembers_OnEnum_ReturnsEnumMembers()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var members = await _symbolNavigationEngine.GetContainerMembersAsync("ToolScope.cs", "ToolScope");

        Assert.That(members.Select(m => m.Name), Is.EquivalentTo(new[] { "file", "project", "solution" }));
        Assert.That(members, Has.All.Matches<SymbolNavigationEngine.ContainerMemberInfo>(m => m?.Kind == "enumMember"));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_PropertyWithDocCommentAttributeAndInitializer_ReturnsFullDeclaration()
    {
        var source = """
            public class Holder
            {
                /// <summary>d</summary>
                [Obsolete]
                public string Name { get; set; } = "x";
            }
            """;
        SetSource(source, "MemberSourceProp.cs");

        var (outcome, message, errorCode, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceProp.cs", "Name");

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified), message);
        Assert.That(errorCode, Is.Null);
        Assert.That(info, Is.Not.Null);
        Assert.That(info!.Name, Is.EqualTo("Name"));
        Assert.That(info.Kind, Is.EqualTo("property"));
        Assert.That(info.Source, Does.StartWith("/// <summary>d</summary>"));
        Assert.That(info.Source, Does.Contain("[Obsolete]"));
        Assert.That(info.Source, Does.Contain("public string Name { get; set; } = \"x\";"));
        Assert.That(info.MemberStartLine, Is.EqualTo(3));
        Assert.That(info.MemberEndLine, Is.EqualTo(5));
        Assert.That(info.IsComplete, Is.True);
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_Method_ReturnsFullBody()
    {
        var source = """
            public class Holder
            {
                public int Add(int a, int b)
                {
                    var sum = a + b;
                    return sum;
                }

                public int Other;
            }
            """;
        SetSource(source, "MemberSourceMethod.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceMethod.cs", "Add");

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified), message);
        Assert.That(info!.Kind, Is.EqualTo("method"));
        Assert.That(info.Source, Does.Contain("var sum = a + b;"));
        Assert.That(info.Source, Does.Contain("return sum;"));
        Assert.That(info.Source.TrimEnd(), Does.EndWith("}"));
        Assert.That(info.Source, Does.Not.Contain("Other"));
        Assert.That(info.MemberStartLine, Is.EqualTo(3));
        Assert.That(info.MemberEndLine, Is.EqualTo(7));
        Assert.That(info.IsComplete, Is.True);
    }

    [Test]
    [Category("MemberSourceInfo")]
    [Category("SymbolNavigationEngine")]
    // A containerName that does not hold the member is refused.
    public async Task GetMemberSource_WrongContainer_RefusesAsync()
    {
        var source = """
            public class Holder
            {
                public int Add(int a, int b)
                {
                    var sum = a + b;
                    return sum;
                }
            }
            """;
        SetSource(source, "MemberSourceWrongContainer.cs");

        await Assert.ThrowsAsync<NotFoundException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync(
            "MemberSourceWrongContainer.cs", "Add", "Missing", null, null, null));
    }

    [Test]
    [Category("MemberSourceInfo")]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_ClassTargetWrongContainer_RefusesAsync()
    {
        SetSource("public class Holder { public int Add(int a, int b) { return a + b; } }", "MemberSourceClassWrong.cs");

        await Assert.ThrowsAsync<NotFoundException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync(
            "MemberSourceClassWrong.cs", "Holder", "Missing", null, null, null, preferredTarget: PreferredTarget.@class));
    }

    [Test]
    [Category("MemberEditEngine")]
    public async Task RemoveMember_ClassTargetWithoutType_RetryDropsPreferredTargetAsync()
    {
        SetSource("public class Holder { public void Run() { } }", "ClassRetry.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _memberEditEngine.RemoveMemberAsync("ClassRetry.cs", "Run", preferredTarget: PreferredTarget.@class));

        var retry = ex!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
            Assert.That(retry.Set, Is.Empty);
            Assert.That(retry.Remove, Is.EqualTo(new[] { "preferredTarget" }));
        }
    }

    [Test]
    [Category("MemberEditEngine")]
    public async Task RemoveMember_ConstructorTargetWithoutConstructor_RetrySetsClassAsync()
    {
        SetSource("public class Holder { }", "CtorRetry.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _memberEditEngine.RemoveMemberAsync("CtorRetry.cs", "Holder", preferredTarget: PreferredTarget.constructor));

        var retry = ex!.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Constructor));
            Assert.That(retry.Set["preferredTarget"], Is.EqualTo("class"));
            Assert.That(retry.Remove, Is.Empty);
        }
    }

    [Test]
    [Category("MemberSourceInfo")]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_ClassTargetContainerNamesTheType_ReturnsTheTypeAsync()
    {
        var source = """
            public class Holder
            {
                public Holder() { }
                public int Add(int a, int b) { return a + b; }
            }
            """;
        SetSource(source, "MemberSourceClassOwnName.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync(
            "MemberSourceClassOwnName.cs", "Holder", "Holder", null, null, null, preferredTarget: PreferredTarget.@class);

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.MemberStartLine, Is.EqualTo(1));
    }

    [Test]
    [Category("MemberSourceInfo")]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_ContainerNamesTheInterface_ReturnsItsMemberAsync()
    {
        var source = """
            public interface IRunner
            {
                void Run();
            }
            public class Runner : IRunner
            {
                public void Run() { }
            }
            """;
        SetSource(source, "MemberSourceInterfaceContainer.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync(
            "MemberSourceInterfaceContainer.cs", "Run", "IRunner", null, null, null);

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("method"));
        Assert.That(info.MemberStartLine, Is.EqualTo(3));
    }

    [Test]
    [Category("MemberSourceInfo")]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_ContainerNamesCtorlessType_ReturnsTheTypeAsync()
    {
        var source = """
            public class Widget
            {
                public int Size { get; set; }
            }
            """;
        SetSource(source, "MemberSourceCtorless.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync(
            "MemberSourceCtorless.cs", "Widget", "Widget", null, null, null);

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.MemberStartLine, Is.EqualTo(1));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_MissingMember_ReturnsTargetNotFoundWithNotFoundCode()
    {
        SetSource("public class Holder { public int A; }", "MemberSourceMissing.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceMissing.cs", "DoesNotExist"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_OverloadsWithoutSnippet_ReturnsCannotEditAmbiguous()
    {
        var source = """
            public class Holder
            {
                public void Run(int x) { }
                public void Run(string s) { }
            }
            """;
        SetSource(source, "MemberSourceOverload.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceOverload.cs", "Run"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_Overloads_ThrowsAmbiguousWithOneCandidatePerOverload()
    {
        var source = """
            public class Holder
            {
                public void Run(int x) { }
                public void Run(string s) { }
            }
            """;
        SetSource(source, "MemberSourceSink.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceSink.cs", "Run"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates.All(c => c.Counted), Is.True);
        Assert.That(ex.Candidates.All(c => !string.IsNullOrEmpty(c.ContextSnippet)), Is.True);
        Assert.That(ex.Candidates.All(c => c.Line > 0), Is.True);
    }

    [Test]
    [Category("MemberRefactoringEngine")] // sentinel:auto-category
    public async Task ReplaceMember_SnippetMatchesBothOverloads_ThrowsAmbiguousWithStructuredCandidates()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(double x) { }",
                contextSnippet: "public void Foo(");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        var candidateSignatures = string.Join("|", ex.Candidates!.Select(c => c.Signature));
        Assert.That(candidateSignatures, Does.Contain("int").And.Contain("string"));
    }

    [Test]
    [Category("MemberRefactoringEngine")]
    public async Task ReplaceMember_BareOverloadedName_RowsOfferDeclarationLineAsContextSnippet()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(double x) { }");
        });

        // Member reads memberName as a bare identifier, so each row must offer the overload's declaration line as contextSnippet.
        Assert.That(ex.Message, Is.EqualTo(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Foo", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 4, 5 }));
        Assert.That(ex.Candidates!.SelectMany(c => c.Selections!).Select(s => s.ContextSnippet), Has.Some.EqualTo("public void Foo(int x) { }"));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_OverloadsWithSnippet_ReturnsMatchingOverload()
    {
        var source = """
            public class Holder
            {
                public void Run(int x) { }
                public void Run(string s) { }
            }
            """;
        SetSource(source, "MemberSourceOverloadSnippet.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceOverloadSnippet.cs", "Run", contextSnippet: "Run(string s)");

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified), message);
        Assert.That(info!.Source, Does.Contain("string s"));
        Assert.That(info.Source, Does.Not.Contain("int x"));
        Assert.That(info.MemberStartLine, Is.EqualTo(4));
    }

    private const string OverloadedRunSource = """
        public class Holder
        {
            public void Run(int x) { }
            public void Run(string s) { }
        }
        """;

    [Test]
    public async Task AddModifier_SnippetMatchesBothOverloads_ThrowsAmbiguous()
    {
        SetSource(OverloadedRunSource, "RunAmbiguous.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _modifierEditEngine.AddModifierAsync("RunAmbiguous.cs", "Run", "static", contextSnippet: "public void Run(");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Message, Does.Contain("ambiguous").IgnoreCase);
    }

    [Test]
    public async Task AddModifier_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _modifierEditEngine.AddModifierAsync("RunNotFound.cs", "Run", "static", contextSnippet: "public void Run(double d)");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveModifier_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunRemoveNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _modifierEditEngine.RemoveModifierAsync("RunRemoveNotFound.cs", "Run", "static", contextSnippet: "public void Run(double d)");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddAttribute_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunAddAttrNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.AddAttributeAsync("RunAddAttrNotFound.cs", "Run", "Obsolete", contextSnippet: "public void Run(double d)");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task ReplaceAttribute_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunReplaceAttrNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.ReplaceAttributeAsync("RunReplaceAttrNotFound.cs", "Run", "Obsolete", "[Obsolete(\"x\")]", contextSnippet: "public void Run(double d)");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveAttribute_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunRemoveAttrNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.RemoveAttributeAsync("RunRemoveAttrNotFound.cs", "Run", "Obsolete", contextSnippet: "public void Run(double d)");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task InsertMemberAfter_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.InsertMemberAfterAsync("HolderNotFound.cs", "Holder", "Run", "public void Added() { }", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveBaseType_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder : IFoo
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderRemoveBaseNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _baseTypeEditEngine.RemoveBaseTypeAsync("HolderRemoveBaseNotFound.cs", "Holder", "IFoo", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddBaseType_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderAddBaseNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _baseTypeEditEngine.AddBaseTypeAsync("HolderAddBaseNotFound.cs", "Holder", "IFoo", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveMember_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderRemoveNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync("HolderRemoveNotFound.cs", "Run", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddMember_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderAddNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.AddMembersAsync("HolderAddNotFound.cs", "Holder", "public void Added() { }", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddModifier_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _modifierEditEngine.AddModifierAsync("MissingFileForNotFoundPin.cs", "Holder", "static");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task RemoveAttribute_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.RemoveAttributeAsync("MissingFileForNotFoundPin.cs", "Holder", "Obsolete");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task AddMember_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.AddMembersAsync("MissingFileForNotFoundPin.cs", "Holder", "public void Added() { }");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task RemoveMember_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync("MissingFileForNotFoundPin.cs", "Run");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ReplaceMember_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("MissingFileForNotFoundPin.cs", "Run", "public void Run(int x) { }");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task AddBaseType_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _baseTypeEditEngine.AddBaseTypeAsync("MissingFileForNotFoundPin.cs", "Holder", "IFoo");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ChangeAccessibility_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.ChangeAccessibilityAsync("MissingFileForNotFoundPin.cs", "Run", AccessibilityLevel.@public);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task SortMembers_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.SortMembersAsync("MissingFileForNotFoundPin.cs", "Holder");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InsertMemberBefore_SnippetMatchesNothing_ThrowsNotFound()
    {
        const string holderSource = """
            namespace TestProj;

            public class Holder
            {
                public void Run(int x) { }
            }
            """;
        SetSource(holderSource, "HolderBeforeNotFound.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.InsertMemberBeforeAsync("HolderBeforeNotFound.cs", "Holder", "Run", "public void Added() { }", contextSnippet: "public class Missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task ApplyModifierBatch_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "RunBatchNotFound.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _modifierEditEngine.ApplyModifierBatchAsync(
                "RunBatchNotFound.cs",
                [new(0, "Run", "static", AddRemoveAction.add, "public void Run(double d)", null, null)]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ApplyModifierBatch_MissingFile_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "Present.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _modifierEditEngine.ApplyModifierBatchAsync(
                "NoSuchFile.cs",
                [new(0, "Run", "static", AddRemoveAction.add, "public void Run(double d)", null, null)]);
        });

        Assert.That(ex.Message, Does.Contain("NoSuchFile"));
    }

    [Test]
    public async Task ApplyModifierBatch_MixedFailureKinds_ThrowsInvalidArgument()
    {
        SetSource(OverloadedRunSource, "RunBatchMixed.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _modifierEditEngine.ApplyModifierBatchAsync(
                "RunBatchMixed.cs",
                [
                    new(0, "Run", "static", AddRemoveAction.add, "public void Run(double d)", null, null),
                    new(1, "Run", "static", AddRemoveAction.add, "public void Run(", null, null)
                ]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Failures.Select(f => f.ErrorCode).Distinct().Count(), Is.GreaterThan(1), "The failures must carry more than one kind, so the batch proves mixing.");
    }

    [Test]
    public async Task ApplyAttributeBatch_TargetMissing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "AttrBatchNotFound.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _attributeEditEngine.ApplyAttributeBatchAsync(
                "AttrBatchNotFound.cs",
                [new(0, "NoSuchMember", "Obsolete", AttributeModifyAction.add, null, null, null, null)]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ApplyAttributeBatch_MissingFile_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "Present.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.ApplyAttributeBatchAsync(
                "NoSuchFile.cs",
                [new(0, "Run", "Obsolete", AttributeModifyAction.add, null, "public void Run(double d)", null, null)]);
        });

        Assert.That(ex.Message, Does.Contain("NoSuchFile"));
    }

    [Test]
    public async Task ApplyAttributeBatch_MixedFailureKinds_ThrowsInvalidArgument()
    {
        SetSource(OverloadedRunSource, "AttrBatchMixed.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _attributeEditEngine.ApplyAttributeBatchAsync(
                "AttrBatchMixed.cs",
                [
                    new(0, "Run", "Obsolete", AttributeModifyAction.add, null, "public void Run(double d)", null, null),
                    new(1, "Run", "Obsolete", AttributeModifyAction.add, null, "public void Run(", null, null)
                ]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Failures.Select(f => f.ErrorCode).Distinct().Count(), Is.GreaterThan(1), "The failures must carry more than one kind, so the batch proves mixing.");
    }

    private const string DuplicateTypeSource = """
        namespace A { public class Dup { } }
        namespace B { public class Dup { } }
        """;

    [Test]
    public async Task ApplyBaseTypeBatch_TypeMissing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "BaseBatchNotFound.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _baseTypeEditEngine.ApplyBaseTypeBatchAsync(
                "BaseBatchNotFound.cs",
                [new(0, "NoSuchType", "IDisposable", AddRemoveAction.add, null, null, null)]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ApplyBaseTypeBatch_AmbiguousType_ThrowsAmbiguous()
    {
        SetSource(DuplicateTypeSource, "BaseBatchAmbiguous.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _baseTypeEditEngine.ApplyBaseTypeBatchAsync(
                "BaseBatchAmbiguous.cs",
                [new(0, "Dup", "IDisposable", AddRemoveAction.add, "public class Dup", null, null)]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task ApplyBaseTypeBatch_MixedFailureKinds_ThrowsInvalidArgument()
    {
        SetSource(DuplicateTypeSource, "BaseBatchMixed.cs");

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
        {
            await _baseTypeEditEngine.ApplyBaseTypeBatchAsync(
                "BaseBatchMixed.cs",
                [
                    new(0, "Dup", "IDisposable", AddRemoveAction.add, "no such text anywhere", null, null),
                    new(1, "Dup", "IDisposable", AddRemoveAction.add, "public class Dup", null, null)
                ]);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Failures.Select(f => f.ErrorCode).Distinct().Count(), Is.GreaterThan(1), "The failures must carry more than one kind, so the batch proves mixing.");
    }

    [Test]
    public async Task ApplyBaseTypeBatch_MissingFile_ThrowsNotFound()
    {
        SetSource(DuplicateTypeSource, "Present.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _baseTypeEditEngine.ApplyBaseTypeBatchAsync(
                "NoSuchFile.cs",
                [new(0, "Dup", "IDisposable", AddRemoveAction.add, "public class Dup", null, null)]);
        });

        Assert.That(ex.Message, Does.Contain("NoSuchFile"));
    }

    // ══════════════════════════════════════════════════════════════
    // Engine catch (ToolException) sites copy ex.ErrorCode into the result
    // (a snippet that matches nothing throws ToolNotFoundException from the snippet position lookup).
    // ══════════════════════════════════════════════════════════════

    private const string SnippetMissSource = """
        public class Holder
        {
            public void Run()
            {
                var x = 1;
                System.Console.WriteLine(x);
            }
        }
        """;

    [Test]
    public async Task WrapInTryCatch_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapTryCatchMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _basicRefactoringEngine.WrapInTryCatchAsync("WrapTryCatchMiss.cs", "no such text anywhere", null, null));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task WrapInRegion_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapRegionMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _basicRefactoringEngine.WrapInRegionAsync("WrapRegionMiss.cs", "no such text anywhere", null, null, "R"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task WrapInUsing_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapUsingMiss.cs");
        var semanticEngine = Support.Basic.TestEngines.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingMiss.cs", "no such text anywhere", null, null, "d"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task SafeDeleteSymbol_ContextSnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(DuplicateTypeSource, "SafeDeleteMiss.cs");
        var refinementEngine = Support.Basic.TestTools.Create<StructuralRefinementEngine>(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await refinementEngine.SafeDeleteSymbolAsync("SafeDeleteMiss.cs", "Dup", "no such text anywhere", null, null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task ExtractMethod_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "ExtractMethodMiss.cs");
        var augmentEngine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await augmentEngine.ExtractMethodSafeAsync("ExtractMethodMiss.cs", "Extracted", "no such text anywhere"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ExtractConstantSafe_SnippetMatchesNothing_ThrowsNotFound()
    {
        var path = Path.Combine(Path.GetTempPath(), $"extract-constant-miss-{Guid.NewGuid():N}.cs");
        await File.WriteAllTextAsync(path, SnippetMissSource);
        try
        {
            var augmentEngine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);

            var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await augmentEngine.ExtractConstantSafeAsync(path, "no such text anywhere", "MyConst"));
            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(OverloadedRunSource, "MemberSourceSnippetMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceSnippetMiss.cs", "Run", contextSnippet: "public void Run(double d)"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task IsEnumContainer_UnresolvableSnippet_SwallowsToolExceptionAndReturnsFalse()
    {
        SetSource("namespace A { public class Dup { } }\nnamespace B { public enum Dup { X } }\n", "DupContainers.cs");

        var isEnum = await _symbolNavigationEngine.IsEnumContainerAsync("DupContainers.cs", "Dup", contextSnippet: "no such text anywhere");

        Assert.That(isEnum, Is.False, "The pre-check swallows resolution failures so the real method can surface them.");
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetContainerMembers_UnresolvableSnippet_ReturnsCannotEditWithMessage()
    {
        SetSource("namespace A { public class Dup { } }\nnamespace B { public enum Dup { X } }\n", "DupContainersMembers.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _symbolNavigationEngine.GetContainerMembersAsync("DupContainersMembers.cs", "Dup", contextSnippet: "no such text anywhere"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_TypeName_ReturnsWholeTypeSource()
    {
        SetSource("public class Holder { public int A; }", "MemberSourceType.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceType.cs", "Holder");
        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.Name, Is.EqualTo("Holder"));
        Assert.That(info.Source, Does.Contain("public class Holder"));
        Assert.That(info.Source, Does.Contain("public int A;"));
        Assert.That(info.IsComplete, Is.True);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_NestedTypeName_ReturnsNestedTypeSource()
    {
        SetSource("public class Outer { public class Inner { public int B; } public int C; }", "MemberSourceNested.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceNested.cs", "Inner");
        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.Source, Does.Contain("class Inner"));
        Assert.That(info.Source, Does.Contain("public int B;"));
        Assert.That(info.Source, Does.Not.Contain("class Outer"));
        Assert.That(info.Source, Does.Not.Contain("public int C;"));
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_InterfaceAndEnumTypeNames_ReturnKindsAndSource()
    {
        SetSource("public interface IFoo { void M(); }\npublic enum Color { Red, Green }", "MemberSourceKinds.cs");

        var (ifaceOutcome, _, _, iface) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceKinds.cs", "IFoo");
        Assert.That(ifaceOutcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(iface!.Kind, Is.EqualTo("interface"));
        Assert.That(iface.Source, Does.Contain("void M();"));

        var (enumOutcome, _, _, enumInfo) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceKinds.cs", "Color");
        Assert.That(enumOutcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(enumInfo!.Kind, Is.EqualTo("enum"));
        Assert.That(enumInfo.Source, Does.Contain("Red"));
        Assert.That(enumInfo.Source, Does.Contain("Green"));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_EnumMember_ReturnsMemberDeclaration()
    {
        var source = """
            public enum Color
            {
                Red = 1,
                Green = 2
            }
            """;
        SetSource(source, "MemberSourceEnum.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceEnum.cs", "Green");

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified), message);
        Assert.That(info!.Kind, Is.EqualTo("enumMember"));
        Assert.That(info.Source, Is.EqualTo("Green = 2"));
        Assert.That(info.MemberStartLine, Is.EqualTo(4));
    }

    [Test]
    [Category("MemberSourceInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetMemberSource_MethodLongerThanCap_TruncatesToTwoHundredLines()
    {
        // 250-line method: signature, "{", 247 body lines, "}".
        var body = string.Join("\n", Enumerable.Repeat("        counter++;", 247));
        var source = "public class Holder\n{\n    private int counter;\n\n    public void Big()\n    {\n" + body + "\n    }\n}\n";
        SetSource(source, "MemberSourceLong.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceLong.cs", "Big");

        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified), message);
        Assert.That(info!.IsComplete, Is.False);
        Assert.That(info.Source.Split('\n'), Has.Length.EqualTo(200));
        Assert.That(info.MemberStartLine, Is.EqualTo(5));
        Assert.That(info.MemberEndLine, Is.EqualTo(5 + 250 - 1));
    }

    [Test]
    [Category("ContainerMemberInfo")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task GetContainerMembers_AttributedMembers_SignatureExcludesAttributeLine()
    {
        var source = """
            public class Holder
            {
                [Obsolete]
                public string? Name { get; set; }

                [Obsolete]
                public void Run(int x) { }

                public int Plain;
            }
            """;
        SetSource(source, "Attributed.cs");

        var members = await _symbolNavigationEngine.GetContainerMembersAsync("Attributed.cs", "Holder");

        // Verify signatures exclude attribute text
        var nameProperty = members.FirstOrDefault(m => m.Name == "Name");
        Assert.That(nameProperty, Is.Not.Null);
        Assert.That(nameProperty!.Signature, Is.EqualTo("public string? Name"));
        Assert.That(nameProperty.Signature, Does.Not.StartWith("["));

        var runMethod = members.FirstOrDefault(m => m.Name == "Run");
        Assert.That(runMethod, Is.Not.Null);
        Assert.That(runMethod!.Signature, Is.EqualTo("public void Run(int x)"));
        Assert.That(runMethod.Signature, Does.Not.StartWith("["));

        var plainField = members.FirstOrDefault(m => m.Name == "Plain");
        Assert.That(plainField, Is.Not.Null);
        Assert.That(plainField!.Signature, Is.EqualTo("public int Plain"));
        Assert.That(plainField.Signature, Does.Not.StartWith("["));

        // Verify no member has attribute in signature
        Assert.That(members, Has.All.Matches<SymbolNavigationEngine.ContainerMemberInfo>(m => !(m?.Signature?.StartsWith("[") ?? false)));
    }

    [Test]
    public async Task AddEnumMember_Appends_WhenNoPositionGiven()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var result = await _enumMemberEditEngine.AddEnumMemberAsync("ToolScope.cs", "ToolScope", "process");

        Assert.That(result.UpdatedText, Does.Contain("process"));
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
    }

    [Test]
    public async Task AddEnumMember_InsertsAfterNamedMember()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var result = await _enumMemberEditEngine.AddEnumMemberAsync("ToolScope.cs", "ToolScope", "process", afterMemberName: "project");

        Assert.That(result.UpdatedText, Does.Contain("process"));
        var projectIndex = result.UpdatedText.IndexOf("project", StringComparison.Ordinal);
        var processIndex = result.UpdatedText.IndexOf("process", StringComparison.Ordinal);
        Assert.That(processIndex, Is.GreaterThan(projectIndex), "'process' should appear after 'project' in the member list.");
    }

    [Test]
    public async Task AddEnumMember_DuplicateName_ThrowsTargetIneligible()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _enumMemberEditEngine.AddEnumMemberAsync("ToolScope.cs", "ToolScope", "project");
        });

        Assert.That(ex!.Message, Does.Contain("already has a member named"));
        Assert.That(ex.Message, Does.Contain("project"));
    }

    [Test]
    public async Task RemoveEnumMember_RemovesNamedMember()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var result = await _enumMemberEditEngine.RemoveEnumMemberAsync("ToolScope.cs", "ToolScope", "project");

        Assert.That(result.UpdatedText, Does.Not.Contain("project"));
        Assert.That(result.UpdatedText, Does.Contain("file"));
        Assert.That(result.UpdatedText, Does.Contain("solution"));
    }

    [Test]
    public async Task RemoveEnumMember_NotFound_ThrowsNotFound()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _enumMemberEditEngine.RemoveEnumMemberAsync("ToolScope.cs", "ToolScope", "nonexistent");
        });

        Assert.That(ex!.Message, Does.Contain("Declared in enum 'ToolScope': file, project, solution."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
    }

    [Test]
    public async Task RemoveEnumMember_LastMember_ThrowsTargetIneligible()
    {
        SetSource(@"
public enum Singleton
{
    only
}
", "Singleton.cs");

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _enumMemberEditEngine.RemoveEnumMemberAsync("Singleton.cs", "Singleton", "only");
        });

        Assert.That(ex!.Message, Does.Contain("no members"));
    }

    [Test]
    public async Task ReplaceEnumMember_SubstitutesNamedMemberInPlace()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var result = await _enumMemberEditEngine.ReplaceEnumMemberAsync("ToolScope.cs", "ToolScope", "project", "workspace=5");

        Assert.That(result.UpdatedText, Does.Contain("workspace"));
        Assert.That(result.UpdatedText, Does.Not.Contain("project"));
        Assert.That(result.UpdatedText, Does.Contain("file"));
        Assert.That(result.UpdatedText, Does.Contain("solution"));
    }

    [Test]
    public async Task ReplaceEnumMember_NotFound_ThrowsNotFound()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _enumMemberEditEngine.ReplaceEnumMemberAsync("ToolScope.cs", "ToolScope", "nonexistent", "workspace");
        });

        Assert.That(ex!.Message, Does.Contain("Declared in enum 'ToolScope': file, project, solution."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task TryGetEnumMemberContainerName_OnEnumMember_ReturnsEnumName()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var containerName = await _symbolNavigationEngine.TryGetEnumMemberContainerNameAsync("ToolScope.cs", "project");

        Assert.That(containerName, Is.EqualTo("ToolScope"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task TryGetEnumMemberContainerName_OnRegularMember_ReturnsNull()
    {
        SetSource(@"
public class Animal
{
    public string Name { get; set; }
}
", "Animal.cs");

        var containerName = await _symbolNavigationEngine.TryGetEnumMemberContainerNameAsync("Animal.cs", "Name");

        Assert.That(containerName, Is.Null);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task TryGetEnumMemberContainerName_NotFound_ReturnsNull()
    {
        SetSource(ToolScopeEnumSource, "ToolScope.cs");

        var containerName = await _symbolNavigationEngine.TryGetEnumMemberContainerNameAsync("ToolScope.cs", "nonexistent");

        Assert.That(containerName, Is.Null);
    }

    // ══════════════════════════════════════════════════════════════
    // AddTopLevelTypeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddTopLevelType_Enum_AddsToSingleNamespace()
    {
        SetSource(@"
namespace MyApp;

public class Widget { }
", "Widget.cs");

        var result = await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public enum BuildOutcome { IsSuccess, Failure }");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public enum BuildOutcome"));
        Assert.That(result.UpdatedText, Does.Contain("public class Widget"), "Existing type should still be present.");
    }

    [Test]
    public async Task AddTopLevelType_Class_AddsToBlockScopedNamespace()
    {
        SetSource(@"
namespace MyApp
{
    public class Widget { }
}
", "Widget.cs");

        var result = await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public class Gadget { }");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public class Gadget"));
        Assert.That(result.UpdatedText, Does.Contain("public class Widget"));
    }

    [Test]
    public async Task AddTopLevelType_NoNamespace_AddsToCompilationUnit()
    {
        SetSource(@"
public class Widget { }
", "Widget.cs");

        var result = await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public class Gadget { }");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public class Gadget"));
        Assert.That(result.UpdatedText, Does.Contain("public class Widget"));
    }

    [Test]
    public async Task AddTopLevelType_MultipleNamespaces_ThrowsAmbiguous()
    {
        SetSource(@"
namespace MyApp.First
{
    public class Widget { }
}

namespace MyApp.Second
{
    public class Gizmo { }
}
", "Widget.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public class Gadget { }");
        });

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task AddTopLevelType_MultipleNamespaces_NamespaceNameDisambiguates()
    {
        SetSource(@"
namespace MyApp.First
{
    public class Widget { }
}

namespace MyApp.Second
{
    public class Gizmo { }
}
", "Widget.cs");

        var result = await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public class Gadget { }", namespaceName: "MyApp.Second");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public class Gadget"));
    }

    [Test]
    public async Task AddTopLevelType_NotATypeDeclaration_ThrowsInvalidArgument()
    {
        SetSource(@"
namespace MyApp;

public class Widget { }
", "Widget.cs");

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
        {
            await _memberEditEngine.AddTopLevelTypeAsync("Widget.cs", "public string Foo() => \"bar\";");
        });

        Assert.That(ex!.Message, Does.Contain("did not parse as a type declaration"));
    }

    // ══════════════════════════════════════════════════════════════
    // ModifyEnumAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task ModifyEnum_AppendsValueToEnum()
    {
        SetSource(@"
public enum Color
{
    Red,
    Green
}
", "Color.cs");

        var result = await _enumMemberEditEngine.ModifyEnumAsync("Color.cs", "Color", "Red,Green,Blue");

        Assert.That(result.UpdatedText, Does.Contain("Blue"), "New enum value should be present.");
        Assert.That(result.UpdatedText, Does.Contain("Red"), "Existing values should remain.");
    }

    [Test]
    public async Task ModifyEnum_WithExplicitValue()
    {
        SetSource(@"
public enum Status
{
    Active,
    Inactive
}
", "Status.cs");

        var result = await _enumMemberEditEngine.ModifyEnumAsync("Status.cs", "Status", "Active,Inactive,Archived=99");

        Assert.That(result.UpdatedText, Does.Contain("Archived"), "New value should be present.");
        Assert.That(result.UpdatedText, Does.Contain("99"), "Explicit integer value should be present.");
    }

    [Test]
    public async Task ModifyEnum_RemovesAndReordersValues()
    {
        SetSource(@"
public enum Color
{
    Red,
    Green,
    Blue
}
", "Color.cs");

        var result = await _enumMemberEditEngine.ModifyEnumAsync("Color.cs", "Color", "Blue,Red");

        Assert.That(result.UpdatedText, Does.Contain("Blue"));
        Assert.That(result.UpdatedText, Does.Contain("Red"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Green"), "Omitted value should be removed.");
        Assert.That(result.Message, Does.Contain("removed Green"));
        Assert.That(result.Message, Does.Contain("reordered"));
    }

    [Test]
    public async Task ModifyEnum_GracefulFallback_ThrowsNotFound()
    {
        SetSource(@"
public class Foo { }
", "Foo.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _enumMemberEditEngine.ModifyEnumAsync("Foo.cs", "NonExistentEnum", "SomeValue");
        });

        Assert.That(ex!.Message, Does.Contain("No enum is declared in '"));
        Assert.That(ex.Facts.OfType<DeclarationNotFoundHint>().Select(h => (h.Key, h.FilePath)), Is.EqualTo(new[] { (DeclarationNotFoundHintKey.NoneDeclared, "Foo.cs") }));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("NonExistentEnum"));
    }

    // ══════════════════════════════════════════════════════════════
    // InsertMemberAfterAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task InsertMemberAfter_InsertsAfterNamedMember()
    {
        SetSource(@"
public class Service
{
    public void Start() { }
    public void Stop() { }
}
", "Service.cs");

        var result = await _memberEditEngine.InsertMemberAfterAsync("Service.cs", "Service", "Start",
            "public void Pause() { }");

        // Pause should appear between Start and Stop
        var startIdx = result.UpdatedText.IndexOf("Start");
        var pauseIdx = result.UpdatedText.IndexOf("Pause");
        var stopIdx = result.UpdatedText.IndexOf("Stop");
        Assert.That(pauseIdx, Is.GreaterThan(startIdx), "Pause should come after Start.");
        Assert.That(pauseIdx, Is.LessThan(stopIdx), "Pause should come before Stop.");
    }

    [Test]
    public async Task InsertMemberAfter_ThrowsNotFoundWhenAfterMemberNotFound()
    {
        const string source = @"
public class Repo
{
    public void Save() { }
}
";
        SetSource(source, "Repo.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.InsertMemberAfterAsync("Repo.cs", "Repo", "NonExistent", "public void Delete() { }");
        });

        Assert.That(ex!.Message, Does.Contain("NonExistent"), "The message must name the missing anchor.");
        Assert.That(ex.Message, Does.Contain("Repo"), "The message must name the container.");
        var hint = ex.Facts.OfType<DeclarationNotFoundHint>().Single();
        Assert.That(hint.Key, Is.EqualTo(DeclarationNotFoundHintKey.NoSimilarName));
        Assert.That(await CurrentTextAsync("Repo.cs"), Is.EqualTo(source), "A missing anchor must write nothing.");
    }

    [Test]
    public async Task InsertMemberAfter_WorksOnLastMember()
    {
        SetSource(@"
public class Widget
{
    public void Draw() { }
}
", "Widget.cs");

        var result = await _memberEditEngine.InsertMemberAfterAsync("Widget.cs", "Widget", "Draw",
            "public void Resize() { }");

        var drawIdx = result.UpdatedText.IndexOf("Draw");
        var resizeIdx = result.UpdatedText.IndexOf("Resize");
        Assert.That(resizeIdx, Is.GreaterThan(drawIdx), "Resize should be after Draw.");
    }

    [Test]
    public async Task InsertMemberAfter_OnEnum_ThrowsTargetIneligible()
    {
        SetSource(@"
public enum ToolScope
{
    file, project, solution
}
", "ToolScope.cs");

        // Enum containers fall back to AddMemberAsync, which throws rather than silently no-op.
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.InsertMemberAfterAsync("ToolScope.cs", "ToolScope", "file", "reproScratchMarker");
        });

        Assert.That(ex!.Message, Does.Contain("Cannot add a member to enum"));
        Assert.That(ex.Message, Does.Contain("ModifyEnum"));
    }
    [Test]
    public async Task InsertMemberAfter_PreservesBlankLineAndSiblingMembers()
    {
        const string source = """

        public class Calc
        {
            public int First() => 1;

            public int Second() => 2;

            public int Third() => 3;
        }

        """;
        SetSource(source, "Calc.cs");

        var result = await _memberEditEngine.InsertMemberAfterAsync("Calc.cs", "Calc", "First", "public int OneAndAHalf() => 1;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public int OneAndAHalf() => 1;"), "New member should be inserted.");

        var firstIdx = result.UpdatedText.IndexOf("public int First()", StringComparison.Ordinal);
        var newIdx = result.UpdatedText.IndexOf("public int OneAndAHalf()", StringComparison.Ordinal);
        var secondIdx = result.UpdatedText.IndexOf("public int Second()", StringComparison.Ordinal);
        var thirdIdx = result.UpdatedText.IndexOf("public int Third()", StringComparison.Ordinal);

        Assert.That(newIdx, Is.GreaterThan(firstIdx));
        Assert.That(secondIdx, Is.GreaterThan(newIdx));
        Assert.That(thirdIdx, Is.GreaterThan(secondIdx), "Third should remain after Second.");

        var betweenFirstAndNew = result.UpdatedText.Substring(firstIdx, newIdx - firstIdx);
        Assert.That(betweenFirstAndNew, Does.Contain("\n\n").Or.Contain("\r\n\r\n"),
            "A blank line must separate the newly inserted member from the preceding sibling (First).");

        var betweenNewAndSecond = result.UpdatedText.Substring(newIdx, secondIdx - newIdx);
        Assert.That(betweenNewAndSecond, Does.Contain("\n\n").Or.Contain("\r\n\r\n"),
            "A blank line must separate the newly inserted member from the following sibling (Second) - " +
            "this is the exact defect from docs/current/blockers/blocking_error_member_replace_strips_blank_line_between_adjacent_members.md.");

        Assert.That(result.UpdatedText, Does.Contain("public int Second() => 2;\r\n\r\n    public int Third")
            .Or.Contain("public int Second() => 2;\n\n    public int Third"),
            "Blank line between untouched siblings Second and Third must survive unchanged - a whole-container " +
            "reformat would collapse or alter it, matching the 2026-09-07 unrelated-method-respacing symptom.");
    }
    // ══════════════════════════════════════════════════════════════
    // InsertMemberBeforeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task InsertMemberBefore_InsertsBeforeNamedMember()
    {
        SetSource(@"
public class Controller
{
    public void Get() { }
    public void Post() { }
}
", "Controller.cs");

        var result = await _memberEditEngine.InsertMemberBeforeAsync("Controller.cs", "Controller", "Post",
            "public void Put() { }");

        var getIdx = result.UpdatedText.IndexOf("Get()");
        var putIdx = result.UpdatedText.IndexOf("Put()");
        var postIdx = result.UpdatedText.IndexOf("Post()");
        Assert.That(putIdx, Is.GreaterThan(getIdx), "Put should come after Get.");
        Assert.That(putIdx, Is.LessThan(postIdx), "Put should come before Post.");
    }

    [Test]
    public async Task InsertMemberBefore_ThrowsNotFoundWhenBeforeMemberNotFound()
    {
        const string source = @"
public class Cache
{
    public void Set() { }
}
";
        SetSource(source, "Cache.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.InsertMemberBeforeAsync("Cache.cs", "Cache", "NonExistent", "public void Evict() { }");
        });

        Assert.That(ex!.Message, Does.Contain("NonExistent"), "The message must name the missing anchor.");
        Assert.That(ex.Message, Does.Contain("Cache"), "The message must name the container.");
        Assert.That(await CurrentTextAsync("Cache.cs"), Is.EqualTo(source), "A missing anchor must write nothing.");
    }

    [Test]
    public async Task InsertMemberBefore_WorksOnFirstMember()
    {
        SetSource(@"
public class Logger
{
    public void Log() { }
    public void Flush() { }
}
", "Logger.cs");

        var result = await _memberEditEngine.InsertMemberBeforeAsync("Logger.cs", "Logger", "Log",
            "public void Init() { }");

        var initIdx = result.UpdatedText.IndexOf("Init");
        var logIdx = result.UpdatedText.IndexOf("Log()");
        Assert.That(initIdx, Is.LessThan(logIdx), "Init should appear before Log.");
    }

    [Test]
    public async Task InsertMemberBefore_OnEnum_ThrowsTargetIneligible()
    {
        SetSource(@"
public enum ToolScope
{
    file, project, solution
}
", "ToolScope.cs");

        // Enum containers fall back to AddMemberAsync, which throws rather than silently no-op.
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.InsertMemberBeforeAsync("ToolScope.cs", "ToolScope", "solution", "reproScratchMarker");
        });

        Assert.That(ex!.Message, Does.Contain("Cannot add a member to enum"));
        Assert.That(ex.Message, Does.Contain("ModifyEnum"));
    }

    // ══════════════════════════════════════════════════════════════
    // AddAttributeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddAttribute_ToClass_WithBrackets()
    {
        SetSource(@"
public class MyController
{
    public void Index() { }
}
", "MyController.cs");

        var result = await _attributeEditEngine.AddAttributeAsync("MyController.cs", "MyController", "[Serializable]");

        Assert.That(result.UpdatedText, Does.Contain("Serializable"), "Attribute should be added to class.");
        Assert.That(result.UpdatedText, Does.Contain("MyController"), "Class should still be present.");
    }

    [Test]
    public async Task AddAttribute_BareTypeNameWithOwnConstructor_IsAmbiguous()
    {
        const string source = @"
public class Widget
{
    public Widget() { }
    public void Run() { }
}
";
        SetSource(source, "Widget.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _attributeEditEngine.AddAttributeAsync("Widget.cs", "Widget", "Serializable"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.Kind).Distinct().Count(), Is.EqualTo(2), "Both the class and its constructor are listed.");
        Assert.That((await CurrentTextAsync("Widget.cs")).ReplaceLineEndings("\n"), Is.EqualTo(source.ReplaceLineEndings("\n")), "The file is unchanged.");
    }

    [Test]
    public async Task AddAttribute_SnippetOnOwnConstructor_TargetsConstructor()
    {
        SetSource(@"
public class Widget
{
    public Widget() { }
    public void Run() { }
}
", "Widget.cs");

        var result = await _attributeEditEngine.AddAttributeAsync("Widget.cs", "Widget", "Obsolete", contextSnippet: "public Widget()");

        var attrIdx = result.UpdatedText.IndexOf("[Obsolete]", StringComparison.Ordinal);
        Assert.That(attrIdx, Is.GreaterThanOrEqualTo(0), "Attribute should be added.");
        Assert.That(attrIdx, Is.GreaterThan(result.UpdatedText.IndexOf("public class Widget", StringComparison.Ordinal)), "Attribute should stay inside the class body.");
        Assert.That(attrIdx, Is.LessThan(result.UpdatedText.IndexOf("public Widget()", StringComparison.Ordinal)), "Attribute should go on the constructor, which follows the attribute.");
    }

    [Test]
    public async Task AddAttribute_ToMethod_WithoutBrackets()
    {
        SetSource(@"
public class Api
{
    public void GetItems() { }
}
", "Api.cs");

        var result = await _attributeEditEngine.AddAttributeAsync("Api.cs", "GetItems", "Obsolete");

        Assert.That(result.UpdatedText, Does.Contain("Obsolete"), "Attribute should be added to method.");
    }

    [Test]
    public async Task AddAttribute_ToClass_WithBrackets_StringArg()
    {
        SetSource(@"
public class Handler
{
    public void Handle() { }
}
", "Handler.cs");

        var result = await _attributeEditEngine.AddAttributeAsync("Handler.cs", "Handler", "[Description(\"My handler\")]");

        Assert.That(result.UpdatedText, Does.Contain("Description"), "Attribute with argument should be added.");
    }

    // ══════════════════════════════════════════════════════════════
    // AddBaseTypeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddBaseType_AddsFirstInterface()
    {
        SetSource(@"
public class Repository
{
    public void Save() { }
}
", "Repository.cs");

        var result = await _baseTypeEditEngine.AddBaseTypeAsync("Repository.cs", "Repository", "IRepository");

        Assert.That(result.UpdatedText, Does.Contain("IRepository"), "Interface should be added to base list.");
    }

    [Test]
    public async Task AddBaseType_AddsSecondInterface()
    {
        SetSource(@"
public class Service : IService
{
    public void Run() { }
}
", "Service.cs");

        var result = await _baseTypeEditEngine.AddBaseTypeAsync("Service.cs", "Service", "IDisposable");

        Assert.That(result.UpdatedText, Does.Contain("IService"), "First interface should still be present.");
        Assert.That(result.UpdatedText, Does.Contain("IDisposable"), "Second interface should be added.");
    }

    [Test]
    public async Task AddBaseType_NoDuplicate_WhenAlreadyPresent()
    {
        SetSource(@"
public class Worker : IWorker
{
    public void Work() { }
}
", "Worker.cs");

        var result = await _baseTypeEditEngine.AddBaseTypeAsync("Worker.cs", "Worker", "IWorker");

        // Only one occurrence in the base list
        var count = System.Text.RegularExpressions.Regex.Matches(result.UpdatedText, "IWorker").Count;
        Assert.That(count, Is.EqualTo(1), "IWorker should not be duplicated.");
    }

    // ══════════════════════════════════════════════════════════════
    // RemoveAttributeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task RemoveAttribute_RemovesExistingAttribute()
    {
        SetSource(@"
[Obsolete]
public class Foo
{
    [Obsolete(""use Bar"")]
    public void DoIt() { }
}
", "Foo.cs");

        var result = (await _attributeEditEngine.RemoveAttributeAsync("Foo.cs", "DoIt", "Obsolete")).Edit;

        Assert.That(result.UpdatedText, Does.Not.Contain("[Obsolete("), "Attribute should be removed from method.");
        Assert.That(result.UpdatedText, Does.Contain("[Obsolete]"), "Class attribute should remain.");
    }

    [Test]
    public async Task RemoveAttribute_BareTypeNameWithOwnConstructor_IsAmbiguous()
    {
        const string source = @"
[Obsolete]
public class Widget
{
    [Obsolete]
    public Widget() { }
    public void Run() { }
}
";
        SetSource(source, "Widget.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _attributeEditEngine.RemoveAttributeAsync("Widget.cs", "Widget", "Obsolete"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.Kind).Distinct().Count(), Is.EqualTo(2), "Both the class and its constructor are listed.");
        Assert.That((await CurrentTextAsync("Widget.cs")).ReplaceLineEndings("\n"), Is.EqualTo(source.ReplaceLineEndings("\n")), "The file is unchanged.");
    }

    [Test]
    public async Task RemoveAttribute_AbsentAttribute_ThrowsNotFound()
    {
        SetSource(@"
public class Bar
{
    public void Run() { }
}
", "Bar.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _attributeEditEngine.RemoveAttributeAsync("Bar.cs", "Run", "Obsolete");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // Observed flaky 2026-08-25: failed under a full-suite/parallel run, passed in isolation and
    // on suite rerun. Not a regression -> see feedback_comment_suspected_flaky_tests memory.
    [Test]
    public async Task RemoveAttribute_MatchesSuffixVariant()
    {
        // RemoveAttributeAsync only targets members (methods/properties/fields), not whole
        // type declarations, so the suffix-matching behavior ("Obsolete" matching
        // "[ObsoleteAttribute]") must be exercised via a member, not the class itself.
        SetSource(@"
public class Baz
{
    [ObsoleteAttribute]
    public void Run() { }
}
", "Baz.cs");

        var result = (await _attributeEditEngine.RemoveAttributeAsync("Baz.cs", "Run", "Obsolete")).Edit;

        Assert.That(result.UpdatedText, Does.Not.Contain("[ObsoleteAttribute]"));
        Assert.That(result.UpdatedText, Does.Contain("public void Run()"));
    }

    [Test]
    [Description("Type-level ambiguity (ResolveTypeByNameOrSnippet) via ModifyBaseType's AddBaseType "
                 + "action: 2 same-named nested types in sibling containers (a genuinely compilable "
                 + "collision per the plan's Task D test guidance - plain top-level name collisions "
                 + "don't compile). Confirms the NearMissList hint also covers the type-level helper, "
                 + "not just the member-level one.")]
    public async Task AddBaseType_TwoNestedTypesSameName_ThrowsNotFoundListsBothCandidates()
    {
        SetSource(@"
public class Outer1
{
    public class Nested { public int A; }
}
public class Outer2
{
    public class Nested { public int B; }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _baseTypeEditEngine.AddBaseTypeAsync("C.cs", "Nested", "IFoo",
                contextSnippet: "this text does not appear anywhere in the file");
        });

        Assert.That(ex.Snippet, Is.Not.Null);
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.EndWith(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Nested", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 4, 8 }));
        Assert.That(ex.Candidates!.All(c => c.Counted), Is.True);
    }

    // ══════════════════════════════════════════════════════════════
    // RemoveBaseTypeAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task RemoveBaseType_RemovesOneInterface()
    {
        SetSource(@"
public class Service : IService, IDisposable
{
    public void Run() { }
    public void Dispose() { }
}
", "Service.cs");

        var result = await _baseTypeEditEngine.RemoveBaseTypeAsync("Service.cs", "Service", "IDisposable");

        Assert.That(result.UpdatedText, Does.Contain("IService"), "IService should remain.");
        Assert.That(result.UpdatedText, Does.Not.Contain("IDisposable"), "IDisposable should be removed.");
    }

    [Test]
    public async Task RemoveBaseType_RemovesOnlyBaseType_LeavesNoBaseList()
    {
        SetSource(@"
public class Child : Parent
{
    public void Act() { }
}
", "Child.cs");

        var result = await _baseTypeEditEngine.RemoveBaseTypeAsync("Child.cs", "Child", "Parent");

        Assert.That(result.UpdatedText, Does.Not.Contain(": Parent"), "Base list should be gone.");
        Assert.That(result.UpdatedText, Does.Contain("public class Child"), "Class declaration should remain.");
    }

    [Test]
    public async Task RemoveBaseType_NoOpWhenNotPresent()
    {
        SetSource(@"
public class Worker : IWorker { }
", "Worker.cs");

        var result = await _baseTypeEditEngine.RemoveBaseTypeAsync("Worker.cs", "Worker", "IDisposable");

        Assert.That(result.UpdatedText, Does.Contain(": IWorker"), "Base list should be unchanged.");
    }

    // ══════════════════════════════════════════════════════════════
    // ChangeAccessibilityAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task ChangeAccessibility_PublicToPrivate()
    {
        SetSource(@"
public class Calc
{
    public int Add(int a, int b) => a + b;
}
", "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "Add", AccessibilityLevel.@private);

        Assert.That(result.UpdatedText, Does.Contain("private int Add"), "Method should now be private.");
        Assert.That(result.UpdatedText, Does.Not.Contain("public int Add"));
    }

    [Test]
    public async Task ChangeAccessibility_PrivateToPublic()
    {
        SetSource(@"
public class Calc
{
    private int _value;
}
", "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "_value", AccessibilityLevel.@public);

        Assert.That(result.UpdatedText, Does.Contain("public int _value"));
    }

    [Test]
    public async Task ChangeAccessibility_ProtectedInternalToInternal()
    {
        SetSource(@"
public class Base
{
    protected internal void Hook() { }
}
", "Base.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Base.cs", "Hook", AccessibilityLevel.@internal);

        Assert.That(result.UpdatedText, Does.Contain("internal void Hook"), "Should be internal.");
        Assert.That(result.UpdatedText, Does.Not.Contain("protected internal void Hook"));
    }

    [Test]
    public async Task ChangeAccessibility_DoesNotReformatUnrelatedMembers()
    {
        const string source = """

        public class Calc
        {
            public int Add(int a, int b) => a + b;

            public int Subtract(int a, int b) => a - b;


            public int Multiply(int a, int b) => a * b;
        }

        """;
        SetSource(source, "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "Add", AccessibilityLevel.@private);

        Assert.That(result.UpdatedText, Does.Contain("private int Add"), "Method should now be private.");
        Assert.That(result.UpdatedText, Does.Contain("public int Subtract(int a, int b) => a - b;\r\n\r\n\r\n    public int Multiply")
            .Or.Contain("public int Subtract(int a, int b) => a - b;\n\n\n    public int Multiply"),
            "Blank lines between untouched members below the edit must survive unchanged - a whole-file reformat would collapse them.");
    }
    [Test]
    public async Task ChangeAccessibility_PreservesLeadingDocComment()
    {
        SetSource(@"
public class Calc
{
    /// <summary>
    /// Does a thing.
    /// </summary>
    private void DoThing() { }
}
", "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "DoThing", AccessibilityLevel.@internal);

        Assert.That(result.UpdatedText, Does.Contain("/// <summary>"), "Doc comment must survive an accessibility change.");
        Assert.That(result.UpdatedText, Does.Contain("/// Does a thing."));
        Assert.That(result.UpdatedText, Does.Contain("internal void DoThing"));
    }
    [Test]
    public async Task RemoveConstructorParameter_UnusedParam_RemovesParamAndField_PreservesOtherMembers()
    {
        SetSource(@"
public class Widget
{
    private readonly string _name;
    private readonly int _size;

    public Widget(string name, int size)
    {
        _name = name;
        _size = size;
    }

    public string Describe() => $""{_name}"";
}
", "Widget.cs");

        var result = await _signatureEditEngine.RemoveConstructorParameterAsync("Widget.cs", "Widget", "size");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("int size"));
        Assert.That(result.UpdatedText, Does.Not.Contain("_size = size"));
        Assert.That(result.UpdatedText, Does.Not.Contain("_size;"));
        Assert.That(result.BackingFieldRemoved, Is.True);
        Assert.That(result.UpdatedText, Does.Contain("_name = name"));
        Assert.That(result.UpdatedText, Does.Contain("public string Describe()"));
    }

    [Test]
    public async Task ReplaceMember_PreservesBlankLinesAndSiblingMembers()
    {
        SetSource(@"
public class Calc
{
    public int First() => 1;

    public int Second() => 2;

    public int Third() => 3;
}
", "Calc.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("Calc.cs", "Second", "public int Second() => 22;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public int First() => 1;"));
        Assert.That(result.UpdatedText, Does.Contain("public int Second() => 22;"));
        Assert.That(result.UpdatedText, Does.Contain("public int Third() => 3;"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public int Second() => 2;"));

        var firstIndex = result.UpdatedText.IndexOf("public int First()", StringComparison.Ordinal);
        var secondIndex = result.UpdatedText.IndexOf("public int Second()", StringComparison.Ordinal);
        var thirdIndex = result.UpdatedText.IndexOf("public int Third()", StringComparison.Ordinal);
        var between1and2 = result.UpdatedText.Substring(firstIndex, secondIndex - firstIndex);
        var between2and3 = result.UpdatedText.Substring(secondIndex, thirdIndex - secondIndex);

        var blankLinesBetween1and2 = 0;
        foreach (var line in between1and2.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                blankLinesBetween1and2++;
            }
        }

        var blankLinesBetween2and3 = 0;
        foreach (var line in between2and3.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                blankLinesBetween2and3++;
            }
        }

        Assert.That(blankLinesBetween1and2, Is.GreaterThanOrEqualTo(1), "Blank line between First and Second must survive.");
        Assert.That(blankLinesBetween2and3, Is.GreaterThanOrEqualTo(1), "Blank line between Second and Third must survive.");
    }

    [Test]
    public async Task ReplaceMember_NewSourceWithDocComment_ReplacesOldDocCommentAndKeepsBlankLine()
    {
        SetSource(@"
public class Calc
{
    public int A() => 1;

    /// <summary>Old.</summary>
    public int B() => 2;
}
", "Calc.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("Calc.cs", "B", "/// <summary>New.</summary>\npublic int B() => 22;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText.Split("New.").Length - 1, Is.EqualTo(1), "The new doc comment must appear exactly once.");
        Assert.That(result.UpdatedText, Does.Not.Contain("Old."), "The old doc comment must be replaced.");
        Assert.That(result.UpdatedText.Split("<summary>").Length - 1, Is.EqualTo(1), "Exactly one doc comment must remain for B.");

        var aIndex = result.UpdatedText.IndexOf("public int A()", StringComparison.Ordinal);
        var docIndex = result.UpdatedText.IndexOf("/// <summary>New.", StringComparison.Ordinal);
        var between = result.UpdatedText.Substring(aIndex, docIndex - aIndex);
        Assert.That(between, Does.Match(@"\n\r?\n"), "The blank line between A and B must survive.");
    }

    [Test]
    public async Task ReplaceMember_NewSourceWithoutDocComment_KeepsOldDocComment()
    {
        SetSource(@"
public class Calc
{
    public int A() => 1;

    /// <summary>Old.</summary>
    public int B() => 2;
}
", "Calc.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("Calc.cs", "B", "public int B() => 22;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText.Split("Old.").Length - 1, Is.EqualTo(1), "The old doc comment must be kept.");
        Assert.That(result.UpdatedText, Does.Contain("public int B() => 22;"));
    }

    [Test]
    public async Task ReplaceMember_OldWithoutDocComment_NewDocCommentIsAdded()
    {
        SetSource(@"
public class Calc
{
    public int A() => 1;

    public int B() => 2;
}
", "Calc.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("Calc.cs", "B", "/// <summary>New.</summary>\npublic int B() => 22;");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("New."));
        Assert.That(result.UpdatedText, Does.Match(@"(?m)^    /// <summary>New\.</summary>"), "The added doc comment must be indented like the method.");
    }

    [Test]
    public async Task RemoveMember_DoesNotReformatUnrelatedSiblingSpacingOrBlankLines()
    {
        SetSource(@"
public class Calc
{
    public string UnrelatedMethodBefore(int    x , int y)
    {
        return (x + y).ToString();
    }

    public int ToBeRemoved() => 0;

    public int UnrelatedMethodAfter() => 1;
}
", "Calc.cs");

        var result = await _memberEditEngine.RemoveMemberAsync("Calc.cs", "ToBeRemoved");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("ToBeRemoved"));

        Assert.That(result.UpdatedText, Does.Contain("public string UnrelatedMethodBefore(int    x , int y)"),
            "RemoveMember must not reformat an unrelated sibling's interior spacing - this is the exact " +
            "'(int    x , int y)' -> '(int x, int y)' respacing symptom from the 2026-09-07 memory " +
            "(project_member_replace_drops_leading_blank_line_and_verify_gap.md, run 5).");

        var beforeIdx = result.UpdatedText.IndexOf("UnrelatedMethodBefore", StringComparison.Ordinal);
        var afterIdx = result.UpdatedText.IndexOf("UnrelatedMethodAfter", StringComparison.Ordinal);
        Assert.That(afterIdx, Is.GreaterThan(beforeIdx));

        var between = result.UpdatedText.Substring(beforeIdx, afterIdx - beforeIdx);
        Assert.That(between, Does.Contain("\n\n").Or.Contain("\r\n\r\n"),
            "A blank line must still separate UnrelatedMethodBefore from UnrelatedMethodAfter after the " +
            "removal - the untouched sibling on the far side of the removed member must not be respaced.");
    }

    [Test]
    public async Task ReplaceMember_WithContainerName_ScopesToRequestedContainerOnly()
    {
        // Regression test for docs/current/blockers/closed/blocking_error_member_replace_ignores_containername_scoping.md:
        // two classes in one file each declare their own same-named Setup() method. Without
        // containerName-based scoping, ReplaceMemberAsync's member lookup fell back to a bare
        // name match and always resolved to the FIRST same-named method in the file, regardless
        // of which containerName was actually requested.
        SetSource(@"
public class FirstAccuracyTests
{
    private int _memberRefactoringEngine;

    public void Setup()
    {
        _memberRefactoringEngine = 1;
    }
}

public class SecondAccuracyTests
{
    private string _memberRefactoringEngine;

    public void Setup()
    {
        _memberRefactoringEngine = ""two"";
    }
}
", "Tests.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("Tests.cs", "Setup", "public void Setup() { _memberRefactoringEngine = 2; }", containerName: "SecondAccuracyTests");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("_memberRefactoringEngine = 1;"),
            "FirstAccuracyTests.Setup() must be left untouched - containerName scoped this replace to SecondAccuracyTests.");
        Assert.That(result.UpdatedText, Does.Contain("_memberRefactoringEngine = 2;"),
            "SecondAccuracyTests.Setup() should have been replaced with the new body.");
        Assert.That(result.UpdatedText, Does.Not.Contain("_memberRefactoringEngine = \"two\";"),
            "The old SecondAccuracyTests.Setup() body must be gone after the replace.");

        var firstIndex = result.UpdatedText.IndexOf("class FirstAccuracyTests", StringComparison.Ordinal);
        var secondIndex = result.UpdatedText.IndexOf("class SecondAccuracyTests", StringComparison.Ordinal);
        var replacedIndex = result.UpdatedText.IndexOf("_memberRefactoringEngine = 2;", StringComparison.Ordinal);
        Assert.That(replacedIndex, Is.GreaterThan(secondIndex),
            "The replaced Setup() body must land inside SecondAccuracyTests, not FirstAccuracyTests.");
        Assert.That(secondIndex, Is.GreaterThan(firstIndex));
    }

    [Test]
    public async Task RemoveMember_WithContainerName_ScopesToRequestedContainerOnly()
    {
        // Sibling regression test: same two-classes-same-method-name scenario, but for
        // RemoveMemberAsync, which shares ReplaceMemberAsync's member-resolution code path
        // and had the identical containerName-ignored bug.
        SetSource(@"
public class FirstAccuracyTests
{
    public void Setup()
    {
    }
}

public class SecondAccuracyTests
{
    public void Setup()
    {
    }
}
", "Tests.cs");

        var result = await _memberEditEngine.RemoveMemberAsync("Tests.cs", "Setup", containerName: "SecondAccuracyTests");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var firstIndex = result.UpdatedText.IndexOf("class FirstAccuracyTests", StringComparison.Ordinal);
        var secondIndex = result.UpdatedText.IndexOf("class SecondAccuracyTests", StringComparison.Ordinal);
        Assert.That(firstIndex, Is.GreaterThanOrEqualTo(0));
        Assert.That(secondIndex, Is.GreaterThanOrEqualTo(0));

        var firstClassBody = result.UpdatedText.Substring(firstIndex, secondIndex - firstIndex);
        Assert.That(firstClassBody, Does.Contain("public void Setup()"),
            "FirstAccuracyTests.Setup() must be left untouched - containerName scoped this remove to SecondAccuracyTests.");

        var secondClassBody = result.UpdatedText.Substring(secondIndex);
        Assert.That(secondClassBody, Does.Not.Contain("public void Setup()"),
            "SecondAccuracyTests.Setup() should have been removed.");
    }

    [Test]
    public async Task AddModifier_PreservesLeadingDocComment()
    {
        SetSource(@"
public class Calc
{
    /// <summary>
    /// Does a thing.
    /// </summary>
    public void DoThing() { }
}
", "Calc.cs");

        var result = await _modifierEditEngine.AddModifierAsync("Calc.cs", "DoThing", "virtual");

        Assert.That(result.UpdatedText, Does.Contain("/// <summary>"), "Doc comment must survive adding a modifier.");
        Assert.That(result.UpdatedText, Does.Contain("/// Does a thing."));
        Assert.That(result.UpdatedText, Does.Contain("virtual void DoThing"));
    }
    [Test]
    public async Task ChangeAccessibility_CrlfDominantFile_ProducesNoStrayLf()
    {
        SetSource("public class Calc\r\n{\r\n    private void DoThing() { }\r\n}\r\n", "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "DoThing", AccessibilityLevel.@internal);

        Assert.That(result.UpdatedText, Does.Contain("internal void DoThing"));

        var text = result.UpdatedText;
        var bareLfCount = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && (i == 0 || text[i - 1] != '\r'))
            {
                bareLfCount++;
            }
        }

        Assert.That(bareLfCount, Is.Zero, "A CRLF-dominant file must not gain any stray bare LF line endings.");
    }

    [Test]
    public async Task ChangeAccessibility_LfDominantFile_ProducesNoStrayCrlf()
    {
        SetSource("public class Calc\n{\n    private void DoThing() { }\n}\n", "Calc.cs");

        var result = await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "DoThing", AccessibilityLevel.@internal);

        Assert.That(result.UpdatedText, Does.Contain("internal void DoThing"));

        var text = result.UpdatedText;
        Assert.That(text, Does.Not.Contain("\r\n"), "An LF-dominant file must not gain any stray CRLF line endings.");
    }

    [Test]
    public async Task ChangeAccessibility_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(@"
public class Calc
{
    public int Add(int a, int b) => a + b;
}
", "Calc.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.ChangeAccessibilityAsync("Calc.cs", "Add", AccessibilityLevel.@private, contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    // AddModifierAsync / RemoveModifierAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddModifier_AddsVirtualToMethod()
    {
        SetSource(@"
public class Base
{
    public void Execute() { }
}
", "Base.cs");

        var result = await _modifierEditEngine.AddModifierAsync("Base.cs", "Execute", "virtual");

        Assert.That(result.UpdatedText, Does.Contain("virtual"), "Method should now be virtual.");
    }

    [Test]
    public async Task AddModifier_IsIdempotent()
    {
        SetSource(@"
public class Base
{
    public virtual void Execute() { }
}
", "Base.cs");

        var result = await _modifierEditEngine.AddModifierAsync("Base.cs", "Execute", "virtual");
        var count = System.Text.RegularExpressions.Regex.Matches(result.UpdatedText, @"\bvirtual\b").Count;

        Assert.That(count, Is.EqualTo(1), "virtual should appear only once.");
    }

    [Test]
    public async Task RemoveModifier_RemovesStatic()
    {
        SetSource(@"
public class Helper
{
    public static void Go() { }
}
", "Helper.cs");

        var result = await _modifierEditEngine.RemoveModifierAsync("Helper.cs", "Go", "static");

        Assert.That(result.UpdatedText, Does.Not.Contain("static void Go"));
        Assert.That(result.UpdatedText, Does.Contain("public void Go"));
    }

    [Test]
    public async Task RemoveModifier_NoOpWhenAbsent()
    {
        SetSource(@"
public class Helper
{
    public void Go() { }
}
", "Helper.cs");

        var result = await _modifierEditEngine.RemoveModifierAsync("Helper.cs", "Go", "static");

        Assert.That(result.UpdatedText, Does.Contain("public void Go"));
        Assert.That(result.UpdatedText, Does.Not.Contain("static"));
    }

    // ══════════════════════════════════════════════════════════════
    // AddPropertyAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddProperty_ReadonlyProperty()
    {
        SetSource(@"
public class Person { }
", "Person.cs");

        var result = await _memberEditEngine.AddPropertyAsync("Person.cs", "Person", "Name", "string", hasSetter: false);

        Assert.That(result.UpdatedText, Does.Contain("string Name"));
        Assert.That(result.UpdatedText, Does.Contain("get;"));
        Assert.That(result.UpdatedText, Does.Not.Contain("set;"));
    }

    [Test]
    public async Task AddProperty_ReadWriteProperty()
    {
        SetSource(@"
public class Person { }
", "Person.cs");

        var result = await _memberEditEngine.AddPropertyAsync("Person.cs", "Person", "Age", "int");

        Assert.That(result.UpdatedText, Does.Contain("int Age"));
        Assert.That(result.UpdatedText, Does.Contain("get;"));
        Assert.That(result.UpdatedText, Does.Contain("set;"));
    }

    [Test]
    public async Task AddProperty_InitOnlyProperty()
    {
        SetSource(@"
public class Record { }
", "Record.cs");

        var result = await _memberEditEngine.AddPropertyAsync("Record.cs", "Record", "Id", "Guid", hasSetter: true, isInit: true);

        Assert.That(result.UpdatedText, Does.Contain("Guid Id"));
        Assert.That(result.UpdatedText, Does.Contain("init;"));
        Assert.That(result.UpdatedText, Does.Not.Contain("set;"));
    }

    // ══════════════════════════════════════════════════════════════
    // AddFieldAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddField_PrivateReadonly()
    {
        SetSource(@"
public class Service { }
", "Service.cs");

        var result = await _memberEditEngine.AddFieldAsync("Service.cs", "Service", "_logger", "ILogger", isReadonly: true);

        Assert.That(result.UpdatedText, Does.Contain("private"));
        Assert.That(result.UpdatedText, Does.Contain("readonly"));
        Assert.That(result.UpdatedText, Does.Contain("ILogger _logger"));
    }

    [Test]
    public async Task AddField_PublicStaticWithInitializer()
    {
        SetSource(@"
public class Config { }
", "Config.cs");

        var result = await _memberEditEngine.AddFieldAsync("Config.cs", "Config", "MaxRetries", "int",
            accessibility: "public", isStatic: true, initializer: "3");

        Assert.That(result.UpdatedText, Does.Contain("public"));
        Assert.That(result.UpdatedText, Does.Contain("static"));
        Assert.That(result.UpdatedText, Does.Contain("int MaxRetries"));
        Assert.That(result.UpdatedText, Does.Contain("= 3"));
    }

    [Test]
    public async Task AddField_PrivateConstWithInitializer()
    {
        SetSource(@"
public class Zones { }
", "Zones.cs");

        var result = await _memberEditEngine.AddFieldAsync("Zones.cs", "Zones", "LocalZone", "int",
            accessibility: "private", initializer: "1", isConst: true);

        Assert.That(result.UpdatedText, Does.Contain("private const int LocalZone = 1;"));
        Assert.That(result.UpdatedText, Does.Not.Contain("static"));
        Assert.That(result.UpdatedText, Does.Not.Contain("readonly"));
    }

    // ══════════════════════════════════════════════════════════════
    // SortMembersAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task SortMembers_FieldsBeforeMethods()
    {
        SetSource(@"
public class Repo
{
    public void Save() { }
    private string _name;
}
", "Repo.cs");

        var result = await _memberEditEngine.SortMembersAsync("Repo.cs", "Repo");

        var fieldIdx = result.UpdatedText.IndexOf("_name", StringComparison.Ordinal);
        var methodIdx = result.UpdatedText.IndexOf("Save()", StringComparison.Ordinal);
        Assert.That(fieldIdx, Is.LessThan(methodIdx), "Fields should appear before methods.");
    }

    [Test]
    public async Task SortMembers_ConstructorBeforeProperties()
    {
        SetSource(@"
public class Dto
{
    public string Name { get; set; }
    public int Age { get; set; }
    public Dto(string name) { Name = name; }
}
", "Dto.cs");

        var result = await _memberEditEngine.SortMembersAsync("Dto.cs", "Dto");

        var ctorIdx = result.UpdatedText.IndexOf("Dto(string name)", StringComparison.Ordinal);
        var propIdx = result.UpdatedText.IndexOf("Name", StringComparison.Ordinal);
        Assert.That(ctorIdx, Is.LessThan(propIdx), "Constructor should appear before properties.");
    }

    [Test]
    public async Task SortMembers_StaticBeforeInstance()
    {
        SetSource(@"
public class Utils
{
    public void InstanceMethod() { }
    public static void StaticMethod() { }
}
", "Utils.cs");

        var result = await _memberEditEngine.SortMembersAsync("Utils.cs", "Utils");

        var staticIdx = result.UpdatedText.IndexOf("StaticMethod()", StringComparison.Ordinal);
        var instanceIdx = result.UpdatedText.IndexOf("InstanceMethod()", StringComparison.Ordinal);
        Assert.That(staticIdx, Is.LessThan(instanceIdx), "Static methods should come before instance methods.");
    }

    // ══════════════════════════════════════════════════════════════
    // AddConstructorParameterAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task AddConstructorParameter_AddsToExistingCtor()
    {
        SetSource(@"
public class OrderService
{
    private readonly IProductRepo _productRepo;
    public OrderService(IProductRepo productRepo)
    {
        _productRepo = productRepo;
    }
    public void Place() { }
}
", "OrderService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("OrderService.cs", "OrderService", "logger", "ILogger");

        Assert.That(result.UpdatedText, Does.Contain("ILogger logger"), "New param should be in ctor signature.");
        Assert.That(result.UpdatedText, Does.Contain("private readonly ILogger _logger"), "Field should be added.");
        Assert.That(result.UpdatedText, Does.Contain("_logger = logger"), "Assignment should be in body.");
        Assert.That(result.ConstructorCreated, Is.False, "An existing constructor is extended, not created.");
    }

    [Test]
    public async Task AddConstructorParameter_CreatesCtorWhenNoneExists()
    {
        SetSource(@"
public class UserService
{
    public void Create() { }
}
", "UserService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("UserService.cs", "UserService", "repo", "IUserRepo");

        Assert.That(result.UpdatedText, Does.Contain("IUserRepo repo"), "New param should be in ctor.");
        Assert.That(result.UpdatedText, Does.Contain("private readonly IUserRepo _repo"), "Field should exist.");
        Assert.That(result.UpdatedText, Does.Contain("_repo = repo"), "Assignment should be in body.");
        Assert.That(result.ConstructorCreated, Is.True, "No constructor existed, so one is created.");
    }

    [Test]
    public async Task AddConstructorParameter_OnlyStaticCtor_CreatesInstanceCtor()
    {
        SetSource(@"
public class Clock
{
    static Clock() { }
    public void Tick() { }
}
", "Clock.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("Clock.cs", "Clock", "repo", "IClockRepo");

        Assert.That(result.ConstructorCreated, Is.True, "Only a static constructor exists, so an instance constructor is created.");
        Assert.That(result.UpdatedText, Does.Contain("public Clock(IClockRepo repo)"), "The new instance constructor takes the parameter.");
    }

    [Test]
    public async Task AddConstructorParameter_UsesCustomFieldName()
    {
        SetSource(@"
public class NotifyService { }
", "NotifyService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("NotifyService.cs", "NotifyService",
            "sender", "IEmailSender", fieldName: "_emailSender");

        Assert.That(result.UpdatedText, Does.Contain("private readonly IEmailSender _emailSender"));
        Assert.That(result.UpdatedText, Does.Contain("_emailSender = sender"));
    }

    [Test]
    public async Task AddConstructorParameter_FieldNameEqualsParamName_DisambiguatesWithUnderscore()
    {
        SetSource(@"
public class OrderService
{
    public void Place() { }
}
", "OrderService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("OrderService.cs", "OrderService",
            "stopwatch", "System.Diagnostics.Stopwatch", fieldName: "stopwatch");

        Assert.That(result.UpdatedText, Does.Contain("private readonly System.Diagnostics.Stopwatch _stopwatch"),
            "Colliding fieldName should be disambiguated to _stopwatch, not left as a bare collision.");
        Assert.That(result.UpdatedText, Does.Contain("_stopwatch = stopwatch"),
            "Assignment must target the disambiguated field, never a self-assignment like 'stopwatch = stopwatch;'.");
        var assignmentStatements = System.Text.RegularExpressions.Regex.Matches(result.UpdatedText, @"\bstopwatch\s*=\s*stopwatch;");
        Assert.That(assignmentStatements, Is.Empty,
            "Must not degenerate into a no-op self-assignment of the parameter to itself.");
        Assert.That(result.Message, Does.Contain("paramName='stopwatch'"));
        Assert.That(result.Message, Does.Contain("fieldName='_stopwatch'"));
    }

    [Test]
    public async Task AddConstructorParameter_FieldNameAlreadyUnderscorePrefixedAndEqualsParam_DisambiguatesWithUnderscore()
    {
        SetSource(@"
public class OrderService
{
    public void Place() { }
}
", "OrderService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("OrderService.cs", "OrderService",
            "stopwatch", "System.Diagnostics.Stopwatch", fieldName: "_stopwatch");

        Assert.That(result.UpdatedText, Does.Contain("private readonly System.Diagnostics.Stopwatch _stopwatch"));
        Assert.That(result.UpdatedText, Does.Contain("_stopwatch = stopwatch"));
    }

    [Test]
    public async Task AddConstructorParameter_ParamNameAlreadyUnderscorePrefixed_StillDisambiguatesViaDoubleUnderscore()
    {
        SetSource(@"
public class OrderService
{
    public void Place() { }
}
", "OrderService.cs");

        var result = await _signatureEditEngine.AddConstructorParameterAsync("OrderService.cs", "OrderService",
            "_stopwatch", "System.Diagnostics.Stopwatch", fieldName: "_stopwatch");

        Assert.That(result.UpdatedText, Does.Contain("private readonly System.Diagnostics.Stopwatch __stopwatch"));
        Assert.That(result.UpdatedText, Does.Contain("__stopwatch = _stopwatch"));
        var assignmentStatements = System.Text.RegularExpressions.Regex.Matches(result.UpdatedText, @"(?<!_)_stopwatch\s*=\s*_stopwatch;");
        Assert.That(assignmentStatements, Is.Empty,
            "Must not degenerate into a no-op self-assignment of the parameter to itself.");
    }

    [Test]
    public async Task AddMember_ShouldAppendToClass()
    {
        // Arrange
        SetSource("public class C { }", "C.cs");
        var member = "public int NewField;";

        // Act
        var result = await _memberEditEngine.AddMembersAsync("C.cs", "C", member);

        // Assert
        Assert.That(result.UpdatedText, Contains.Substring("public int NewField;"));
    }

    [Test]
    public async Task RemoveMember_ShouldDeleteByName()
    {
        // Arrange
        SetSource("public class C { public void Junk() {} public void Keep() {} }", "C.cs");

        // Act
        var result = await _memberEditEngine.RemoveMemberAsync("C.cs", "Junk");

        // Assert
        Assert.That(result.UpdatedText, Does.Not.Contain("void Junk()"));
        Assert.That(result.UpdatedText, Contains.Substring("void Keep()"));
    }

    private const string ApplyDiscountLikeSource =
        "namespace ContosoOrders.Core;\r\n" +
        "\r\n" +
        "public class Order\r\n" +
        "{\r\n" +
        "    // Unused private method: nothing in the solution calls this. Target for DeleteUnusedSymbol.\r\n" +
        "    private string BuildInternalDebugLabel()\r\n" +
        "    {\r\n" +
        "        return $\"[{_customerId}] {_lines.Count} line(s)\";\r\n" +
        "    }\r\n" +
        "\r\n" +
        "    private decimal ApplyDiscount(decimal percentage)\r\n" +
        "    {\r\n" +
        "        // NOTE: this method uses DiscountCalculator, but the using directive for\r\n" +
        "        // ContosoOrders.Core.Discounts is intentionally missing from this file (fully qualified below\r\n" +
        "        // as a workaround) to create a scenario for AddUsingDirective.\r\n" +
        "        return ContosoOrders.Core.Discounts.DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);\r\n" +
        "    }\r\n" +
        "}\r\n";

    [Test]
    public async Task ReplaceMember_ShouldReplaceMethodByName()
    {
        // Arrange
        SetSource("public class C { public void Old() { } }", "C.cs");
        var newSource = "public void New() { Console.WriteLine(\"Hello\"); }";

        // Act
        var result = await _memberEditEngine.ReplaceMemberAsync("C.cs", "Old", newSource);

        // Assert
        Assert.That(result.UpdatedText, Contains.Substring("public void New()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public void Old()"));
    }

    [Test]
    [Description("Regression (ContosoOrders live agent run, attempt 7): ApplyDiscount is a single, "
                 + "non-overloaded method - memberName alone already resolves it unambiguously. The "
                 + "agent nonetheless passed a defensive contextSnippet that didn't match the file "
                 + "(a formatting/indentation mismatch unrelated to which member was targeted), and "
                 + "the call failed twice with 'contextSnippet not found' even though there was "
                 + "nothing to disambiguate. D11 reverses the original fix: a contextSnippet that "
                 + "matches nothing is now NotFound even when the name alone is unambiguous.")]
    public async Task ReplaceMember_SingleNonOverloadedMember_MismatchedContextSnippetIsIgnored()
    {
        SetSource(ApplyDiscountLikeSource, "Order.cs");
        var newSource = "public decimal ApplyDiscount(decimal percentage)\n{\n    return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);\n}";

        await Assert.ThatAsync(async () => await _memberEditEngine.ReplaceMemberAsync("Order.cs", "ApplyDiscount", newSource,
            contextSnippet: "this text does not appear anywhere in the file"), Throws.TypeOf<NotFoundException>());
    }

    [Test]
    [Description("A contextSnippet that matches nothing in the single candidate is NotFound (D11): no write and no warning item.")]
    public async Task ReplaceMember_SingleNonOverloadedMember_MismatchedContextSnippetWarnsOnce()
    {
        SetSource(ApplyDiscountLikeSource, "Order.cs");
        var newSource = "public decimal ApplyDiscount(decimal percentage)\n{\n    return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);\n}";

        await Assert.ThatAsync(async () => await _memberEditEngine.ReplaceMemberAsync("Order.cs", "ApplyDiscount", newSource,
            contextSnippet: "this text does not appear anywhere in the file"), Throws.TypeOf<NotFoundException>());
    }

    [Test]
    public async Task ReplaceMember_SingleNonOverloadedMember_MatchingContextSnippetHasNoWarning()
    {
        SetSource(ApplyDiscountLikeSource, "Order.cs");
        var newSource = "public decimal ApplyDiscount(decimal percentage)\n{\n    return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);\n}";

        var result = await _memberEditEngine.ReplaceMemberAsync("Order.cs", "ApplyDiscount", newSource,
            contextSnippet: "ContosoOrders.Core.Discounts.DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage)");

        Assert.That(result.UpdatedText, Is.Not.Empty, result.Message);
        Assert.That(result.Warnings, Is.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);"));
    }

    [Test]
    public async Task ReplaceMember_SingleNonOverloadedMember_BlankContextSnippetHasNoWarning()
    {
        SetSource(ApplyDiscountLikeSource, "Order.cs");
        var newSource = "public decimal ApplyDiscount(decimal percentage)\n{\n    return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);\n}";

        var result = await _memberEditEngine.ReplaceMemberAsync("Order.cs", "ApplyDiscount", newSource, contextSnippet: "   ");

        Assert.That(result.UpdatedText, Is.Not.Empty, result.Message);
        Assert.That(result.Warnings, Is.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("return DiscountCalculator.ApplyPercentage(CalculateTotal(), percentage);"));
    }

    [Test]
    public async Task ReplaceMember_OverloadedMembers_StillRequireContextSnippetToDisambiguate()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
}", "C.cs");

        // A name with 2+ overloads and no contextSnippet is refused with the candidate list (no first-match).
        var noSnippetEx = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(bool x) { }");
        });
        Assert.That(noSnippetEx.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(noSnippetEx.Message, Is.EqualTo(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Foo", 2)));
        Assert.That(noSnippetEx.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 4, 5 }));

        // A genuinely ambiguous name (2+ overloads) with a non-matching contextSnippet must still fail -
        // the single-candidate bypass must not apply when there IS real ambiguity to resolve.
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(bool x) { }",
                contextSnippet: "this text does not appear anywhere in the file");
        });
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));

        // Every real candidate is listed on the rows, not just the nearest one.
        Assert.That(ex.Message, Does.EndWith(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Foo", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 4, 5 }));
        Assert.That(ex.Candidates!.All(c => c.Counted), Is.True);
    }

    [Test]
    public async Task RemoveMember_OverloadedMembers_NoContextSnippet_Throws_Ambiguous()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync("C.cs", "Foo");
        });
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));

        var result = await _memberEditEngine.RemoveMemberAsync("C.cs", "Foo", contextSnippet: "public void Foo(string x) { }");
        Assert.That(result.UpdatedText, Does.Not.Contain("Foo(string x)"));
        Assert.That(result.UpdatedText, Does.Contain("Foo(int x)"));
    }

    [Test]
    public async Task ChangeAccessibility_OverloadedMembers_NoContextSnippet_Throws_Ambiguous()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _signatureEditEngine.ChangeAccessibilityAsync("C.cs", "Foo", AccessibilityLevel.@private);
        });
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task ReplaceMember_SingleMember_NoContextSnippet_StillSucceeds()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
}", "C.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(bool x) { }");
        Assert.That(result.UpdatedText, Is.Not.Empty);
        Assert.That(result.UpdatedText, Does.Contain("Foo(bool x)"));
    }

    [Test]
    [Description("NearMissList must surface every real candidate a snippet actually matched, not "
                 + "just the first one - the losing NearestSnippet/CorrectedCoordinates strategies "
                 + "only ever showed candidate #1 here, which would mislead an agent into thinking "
                 + "there was one unrelated nearby match instead of 2 genuine ones to choose between.")]
    public async Task ReplaceMember_ThreeOverloads_ThrowsNotFoundListsUpToThreeCandidates()
    {
        SetSource(@"
public class C
{
    public void Foo(int x) { }
    public void Foo(string x) { }
    public void Foo(bool x) { }
}", "C.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public void Foo(double x) { }",
                contextSnippet: "this text does not appear anywhere in the file");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.EndWith(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Foo", 3)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 4, 5, 6 }));
        Assert.That(ex.Candidates!.All(c => c.Counted), Is.True);
    }

    [Test]
    public async Task ReplaceMember_Constructor_ReplacesConstructorBody()
    {
        // Repro for a reported silent no-op when the member name equals the enclosing type name.
        SetSource("public class Foo { public Foo() { } }", "C.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public Foo(int x) { }");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Contains.Substring("Foo(int x)"));
        Assert.That(result.UpdatedText, Does.Not.Contain("Foo()"));
    }

    [Test]
    public async Task ReplaceMember_WholeClassBesideSameNamedConstructor_ReplacesTheClass()
    {
        SetSource("namespace N { public class Foo { public Foo() { } } }", "C.cs");

        var result = await _memberEditEngine.ReplaceMemberAsync("C.cs", "Foo", "public class Foo { }", containerName: "Foo");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.DroppedMembers, Is.EqualTo(new[] { "constructor Foo()" }));
    }

    [Test]
    public async Task BUG_60_RemoveMember_SucceedsWhenMemberUnused()
    {
        const string code = @"
            public class Helper
            {
                public string UnusedMethod() => ""test"";
                
                public void OtherMethod() { }
            }";
        SetSource(code);
        var doc = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None)).Projects.First().Documents.First();
        var filePath = doc.FilePath ?? "Test.cs";
        var result = await _memberEditEngine.RemoveMemberAsync(filePath, "UnusedMethod");
        // Should succeed and remove the unused method
        Assert.That(result.UpdatedText, Does.Not.Contain("UnusedMethod"), "Should remove unused member without errors");
    }

    [Test]
    public async Task RemoveMember_SelfRecursivePrivateHelper_IsRemoved()
    {
        const string code = @"
            public class Walker
            {
                private int Countdown(int n) => n <= 0 ? 0 : Countdown(n - 1);

                public void Run() { }
            }";
        SetSource(code);
        var doc = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None)).Projects.First().Documents.First();
        var filePath = doc.FilePath ?? "Test.cs";
        // Its only usage is its own recursive call, which is inside the removed member and must not block removal
        var result = await _memberEditEngine.RemoveMemberAsync(filePath, "Countdown");
        Assert.That(result.UpdatedText, Does.Not.Contain("Countdown"), "A self-recursive member with no outside usages should be removed");
    }

    [Test]
    public async Task RemoveMember_SelfRecursiveHelperAlsoCalledElsewhere_StillRefused()
    {
        const string code = @"
            public class Walker
            {
                private int Countdown(int n) => n <= 0 ? 0 : Countdown(n - 1);

                public int Run() => Countdown(3);
            }";
        SetSource(code);
        var doc = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None)).Projects.First().Documents.First();
        var filePath = doc.FilePath ?? "Test.cs";
        // Run() is an outside usage, so only the recursive self-call is excluded and removal is still refused
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync(filePath, "Countdown");
        });
        Assert.That(ex!.Message, Does.Contain("Cannot remove member 'Countdown'"), "A usage outside the removed member must still block removal");
    }

    [TestCase("PairWrapper")]
    [TestCase("PairWrapper<TKey, TValue>")]
    [TestCase("PairWrapper<TKey,TValue>")]
    [TestCase("PairWrapper`2")]
    public async Task AddMember_ResolvesAMultiParameterGenericContainerAsync(string containerName)
    {
        // Separate case from the arity-1 type: a naive "strip everything from the first '<'" fix
        // handles Foo<T> but a comma-splitting one does not, and the whitespace variant is the
        // spelling a caller copying from a declaration line actually produces.
        var result = await _memberEditEngine.AddMembersAsync(
            _workspaceManager.ResolveFromWire("Wrappers.cs"),
            containerName,
            "public int Added { get; set; }");

        Assert.That(result.UpdatedText, Is.Not.Empty,
            $"containerName '{containerName}' should resolve to PairWrapper<TKey, TValue>. {result.Message}");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public int Added"));
    }

    [Test]
    public async Task AddMember_NonGenericContainerStillResolvesAsync()
    {
        // Normalization must not disturb the ordinary case, which is the overwhelming majority of
        // calls through this chokepoint.
        var result = await _memberEditEngine.AddMembersAsync(
            _workspaceManager.ResolveFromWire("Wrappers.cs"),
            "PlainType",
            "public int Added { get; set; }");

        Assert.That(result.UpdatedText, Is.Not.Empty, result.Message);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public int Added"));
    }

    [Test]
    public async Task AddMember_UnknownContainer_ThrowsNotFoundListingDeclaredTypes()
    {
        // The old message was the literal "// Container not found." -> no names, and prefixed as if
        // it were a line of code. Listing what's available is what lets the caller correct itself
        // in one turn instead of guessing, and immediately reveals a wrong-file mistake.
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _memberEditEngine.AddMembersAsync(
                _workspaceManager.ResolveFromWire("Wrappers.cs"),
                "NoSuchType",
                "public int Added { get; set; }");
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("No type named 'NoSuchType'"), "must name what was asked for");
            Assert.That(ex.Message, Does.Contain("EngineResultWrapper"));
            Assert.That(ex.Message, Does.Contain("PairWrapper"));
            Assert.That(ex.Message, Does.Contain("PlainType"));
            Assert.That(ex.Message, Does.Not.StartWith("//"),
                "this is an error message, not a line of code");
        }
    }

    // ── Bug 60: RemoveMember -> Doesn't Check for Usages ───────────────────────
    [Test]
    public async Task BUG_60_RemoveMember_ChecksUsagesBeforeRemoving_ThrowsTargetIneligible()
    {
        const string code = @"
public class Helper
{
    public string GetName() => ""Test"";

    public void UseHelper()
    {
        var name = GetName(); // Usage here
    }
}";
        SetSource(code, "Helper.cs");
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync("Helper.cs", "GetName");
        });
        Assert.That(ex!.Message, Does.Contain("Cannot remove member 'GetName'"), "Should refuse to remove a used member");
        Assert.That(ex.Message, Does.Contain("usages"));
    }

    // ────────────────────────────────────────────────────────────────────────────
    // BUG-60: RemoveMember -> Validates Usages Before Removal
    // ────────────────────────────────────────────────────────────────────────────
    [Test]
    public async Task BUG_60_RemoveMember_ErrorsWhenMemberIsUsed_ThrowsTargetIneligible()
    {
        const string code = @"
            public class Helper
            {
                public string GetName() => ""Test"";
                
                public void UseHelper()
                {
                    var name = GetName();
                }
            }";
        SetSource(code);
        var doc = (await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None)).Projects.First().Documents.First();
        var filePath = doc.FilePath ?? "Test.cs";
        // Should refuse because GetName is used in UseHelper
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () =>
        {
            await _memberEditEngine.RemoveMemberAsync(filePath, "GetName");
        });
        Assert.That(ex!.Message, Does.Contain("Cannot remove member 'GetName'"), "Should refuse to remove a used member");
        Assert.That(ex.Message, Does.Contain("usages"));
    }

    [Test]
    public async Task IsDeclarationStillPresentAsync_ExistingMethod_ReturnsTrue_MissingName_ReturnsFalse()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Helper.cs", """
            namespace TestProj;

            public class Helper
            {
                public string UnusedMethod() => "test";
            }
            """)]);
        _workspaceManager.SetTestSolution(solution);

        var present = await _memberEditEngine.IsDeclarationStillPresentAsync("Helper.cs", "UnusedMethod");
        Assert.That(present, Is.True, "An existing method must still resolve before any removal.");

        var missing = await _memberEditEngine.IsDeclarationStillPresentAsync("Helper.cs", "NoSuchMember");
        Assert.That(missing, Is.False, "A name with no declaration must report that nothing resolves.");
    }

    // All four spellings of the same one-type-parameter type. "EngineResultWrapper<T>" is the
    // literal that failed in run 398; the backtick form is the metadata spelling a caller reading
    // a Roslyn/reflection name would supply; the bare form is what already worked.
    [TestCase("EngineResultWrapper")]
    [TestCase("EngineResultWrapper<T>")]
    [TestCase("EngineResultWrapper<TResult>")]
    [TestCase("EngineResultWrapper`1")]
    public async Task AddMember_ResolvesEverySpellingOfAGenericContainerAsync(string containerName)
    {
        var result = await _memberEditEngine.AddMembersAsync(
            _workspaceManager.ResolveFromWire("Wrappers.cs"),
            containerName,
            "public int Added { get; set; }");

        Assert.That(result.UpdatedText, Is.Not.Empty,
            $"containerName '{containerName}' should resolve to EngineResultWrapper<T>. {result.Message}");
        Assert.That(result.UpdatedText, Does.Contain("public int Added"));
    }

    [Test]
    public async Task AddConstructorParameter_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.AddConstructorParameterAsync("Service.cs", "Service", "limit", "int", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddConstructorParameterWithCallSites_NullDefaultAndDefaultValue_ThrowsInvalidArgument()
    {
        SetSource(@"
public class Service
{
    public Service(int count) { }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
        {
            await _signatureEditEngine.AddConstructorParameterWithCallSitesAsync("Service.cs", "Service", "limit", "int", new Dictionary<string, string>(), defaultValue: "0", nullDefault: true);
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Message, Does.Contain("mutually exclusive"));
    }

    [Test]
    public async Task AddConstructorParameterWithCallSites_InvalidCallSiteFixupExpression_ThrowsInvalidArgument()
    {
        SetSource(@"
public class Service
{
    public Service(int count) { }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
        {
            await _signatureEditEngine.AddConstructorParameterWithCallSitesAsync("Service.cs", "Service", "limit", "int", new Dictionary<string, string> { ["Service.cs:5"] = "(((" });
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Message, Does.Contain("not a valid C# argument expression"));
    }

    [Test]
    public async Task AddConstructorParameterWithCallSites_MalformedCallSiteFixupKey_ThrowsInvalidArgument()
    {
        SetSource(@"
public class Service
{
    public Service(int count) { }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
        {
            await _signatureEditEngine.AddConstructorParameterWithCallSitesAsync("Service.cs", "Service", "limit", "int", new Dictionary<string, string> { ["Service.cs"] = "this" });
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Message, Does.Contain("unusable"));
    }

    [Test]
    public async Task RemoveConstructorParameter_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveConstructorParameter_AmbiguousAcrossConstructors_ThrowsAmbiguousWithOneRowPerConstructor()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }

    public Service(int count, string label)
    {
        _count = count;
    }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
        {
            await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Message, Does.EndWith(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("count", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 6, 11 }));
        var snippets = ex.Candidates!.SelectMany(c => c.Selections!).Select(s => s.ContextSnippet).ToList();
        Assert.That(snippets, Has.Some.EqualTo("public Service(int count)"));
        Assert.That(snippets, Has.Some.EqualTo("public Service(int count, string label)"));
    }

    [Test]
    public async Task RemoveConstructorParameter_ContextSnippetOnSecondConstructor_EditsOnlyThatConstructor()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }

    public Service(int count, string label)
    {
        _count = count;
    }
}
", "Service.cs");

        var result = await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count", contextSnippet: "public Service(int count, string label)");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public Service(int count)"));
        Assert.That(result.UpdatedText, Does.Contain("public Service(string label)"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public Service(int count, string label)"));
    }

    [Test]
    public async Task RemoveConstructorParameter_ContextSnippetWithLeadingIndent_EditsOnlyThatConstructor()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }

    public Service(int count, string label)
    {
        _count = count;
    }
}
", "Service.cs");

        var result = await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count", contextSnippet: "    public Service(int count, string label)");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public Service(int count)"));
        Assert.That(result.UpdatedText, Does.Contain("public Service(string label)"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public Service(int count, string label)"));
    }

    [Test]
    public async Task RemoveConstructorParameter_ContextSnippetOutsideConstructors_ThrowsToolNotFound()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }

    public Service(int count, string label)
    {
        _count = count;
    }

    public int Total => _count;
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count", contextSnippet: "public int Total => _count;");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var read = ((NotFoundException)ex).Facts.OfType<RoslynSentinel.Common.NotFound.ReadTargetHint>().Single();
        Assert.That(read.StartLine, Is.EqualTo(6));
    }

    [Test]
    public async Task RemoveConstructorParameter_NoConstructorDeclaresParameter_ThrowsToolNotFound()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "missing");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("'missing'"));
    }

    [Test]
    public async Task GetConstructorParameters_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Service
{
    private readonly int _count;

    public Service(int count)
    {
        _count = count;
    }
}
", "Service.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.GetConstructorParametersAsync("Service.cs", "Service", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task ModifyEnum_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public enum Color
{
    Red,
    Green
}
", "Color.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _enumMemberEditEngine.ModifyEnumAsync("Color.cs", "Color", "Red, Green", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task GetMethodParameters_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Calc
{
    public int Add(int a, int b) => a + b;
}
", "Calc.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.GetMethodParametersAsync("Calc.cs", "Add", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task AddMethodParameter_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Calc
{
    public int Add(int a, int b) => a + b;
}
", "Calc.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.AddMethodParameterAsync("Calc.cs", "Add", "c", "int", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task RemoveMethodParameter_UnmatchedContextSnippet_ThrowsToolNotFound()
    {
        SetSource(@"
public class Calc
{
    public int Add(int a, int b) => a + b;
}
", "Calc.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
        {
            await _signatureEditEngine.RemoveMethodParameterAsync("Calc.cs", "Add", "b", contextSnippet: "NoSuchSnippetAnywhere");
        });

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_OverloadsWithoutSnippet_ThrowsAmbiguousWithBothCandidates()
    {
        var source = """
            public class Holder
            {
                public void Do(int x) { }
                public void Do(string s) { }
                public void Caller() { Do(1); }
            }
            """;
        SetSource(source, "CallersOverloads.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _symbolNavigationEngine.FindCallersAsync("CallersOverloads.cs", "Do"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Message, Is.EqualTo(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Do", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 4 }));
        var names = ex.Candidates!.SelectMany(c => c.Selections!).Select(s => s.Name).ToList();
        Assert.That(names, Has.Some.EqualTo("Do(int)"));
        Assert.That(names, Has.Some.EqualTo("Do(string)"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_OverloadsWithSnippetSelectingStringOverload_ReturnsOnlyThatOverloadsCaller()
    {
        var source = """
            public class Holder
            {
                public void Do(int x) { }
                public void Do(string s) { }
                public void CallDoString() { Do("a"); }
            }
            """;
        SetSource(source, "CallersSnippetString.cs");

        var callers = await _symbolNavigationEngine.FindCallersAsync(
            "CallersSnippetString.cs", "Do", contextSnippet: "public void Do(string s) { }");

        Assert.That(callers, Has.Count.EqualTo(1));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(callers), Does.Contain("CallDoString"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_OverloadsWithSnippetSelectingUncalledOverload_ReturnsNoCallers()
    {
        var source = """
            public class Holder
            {
                public void Do(int x) { }
                public void Do(string s) { }
                public void CallDoString() { Do("a"); }
            }
            """;
        SetSource(source, "CallersSnippetInt.cs");

        var callers = await _symbolNavigationEngine.FindCallersAsync(
            "CallersSnippetInt.cs", "Do", contextSnippet: "public void Do(int x) { }");

        Assert.That(callers, Is.Empty);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindImplementations_InterfaceOverloadsWithoutSnippet_ThrowsAmbiguous()
    {
        var source = """
            public interface IRunner
            {
                void Do(int x);
                void Do(string s);
            }
            public class Runner : IRunner
            {
                public void Do(int x) { }
                public void Do(string s) { }
            }
            """;
        SetSource(source, "ImplOverloads.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _symbolNavigationEngine.FindImplementationsForMemberAsync("ImplOverloads.cs", "Do"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        // The non-virtual implementers cannot have implementations, so only the interface declarations compete.
        Assert.That(ex.Message, Is.EqualTo(RoslynSentinel.Engines.Core.Resolution.SyntaxTargetResolver.AmbiguityMessage("Do", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 4 }));
        var names = ex.Candidates!.SelectMany(c => c.Selections!).Select(s => s.Name).ToList();
        Assert.That(names, Has.Some.EqualTo("Do(int)"));
        Assert.That(names, Has.Some.EqualTo("Do(string)"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_SingleMemberWithoutSnippet_ReturnsCallerUnchanged()
    {
        var source = """
            public class Holder
            {
                public void Only() { }
                public void Caller() { Only(); }
            }
            """;
        SetSource(source, "CallersSingle.cs");

        var callers = await _symbolNavigationEngine.FindCallersAsync("CallersSingle.cs", "Only");

        Assert.That(callers, Has.Count.EqualTo(1));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(callers), Does.Contain("Caller"));
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindImplementations_InterfaceAndImplementerSameSignatureNoSnippet_DoesNotThrow()
    {
        var source = """
            public interface IRunner
            {
                void Do(int x);
            }
            public class Runner : IRunner
            {
                public void Do(int x) { }
            }
            """;
        SetSource(source, "ImplSameSig.cs");

        var implementations = await _symbolNavigationEngine.FindImplementationsForMemberAsync("ImplSameSig.cs", "Do");

        Assert.That(implementations, Is.Not.Null);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_TwoPartialPartsSameFileNoSnippet_DoesNotThrow()
    {
        var source = """
            public partial class Foo
            {
                public void A() { }
            }
            public partial class Foo
            {
                public void B() { A(); }
            }
            """;
        SetSource(source, "PartialFoo.cs");

        var callers = await _symbolNavigationEngine.FindCallersAsync("PartialFoo.cs", "Foo");

        Assert.That(callers, Is.Not.Null);
    }

    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindCallers_GenericArityOverloadsNoSnippet_ThrowsAmbiguous()
    {
        var source = """
            public class Holder
            {
                public void Do<T>(T x) { }
                public void Do(int x) { }
                public void Caller() { Do(1); }
            }
            """;
        SetSource(source, "GenericArity.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _symbolNavigationEngine.FindCallersAsync("GenericArity.cs", "Do"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    [Test]
    public async Task WrapInUsing_SnippetOnNonStatement_MessageNamesFoundKind()
    {
        SetSource(@"public class WrapUsingHdr
{
    public int X;
}", "WrapUsingHdr.cs");
        var semanticEngine = Support.Basic.TestEngines.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingHdr.cs", "public int X;", null, null, "d"));

        Assert.That(ex!.Message, Does.Contain("no statement is there"));
        Assert.That(ex.Message, Does.Contain("FieldDeclaration"));
    }

    [Test]
    public async Task RemoveMember_TypeDeclarationHint_NamesNoToolWhenNoneActive()
    {
        // Arrange
        SetSource("public enum Color { Red, Green }", "Colors.cs");

        // Act
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => _memberEditEngine.RemoveMemberAsync("Colors.cs", "Red", isToolActive: _ => false));

        // Assert
        Assert.That(ex!.Message, Does.Not.Contain("DeleteUnusedSymbol"));
        Assert.That(ex.Message, Does.Not.Contain("ApplyDiff"));
        Assert.That(ex.Message, Does.Not.Contain("ReplaceSnippet"));
        Assert.That(ex.Message, Does.Contain("edit the file directly with the tools available to you"));
    }

    [Test]
    public async Task RemoveMember_TypeDeclarationHint_NamesActiveToolsOnly()
    {
        // Arrange
        SetSource("public enum Color { Red, Green }", "Colors.cs");

        // Act
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => _memberEditEngine.RemoveMemberAsync("Colors.cs", "Red", isToolActive: _ => true));

        // Assert
        Assert.That(ex!.Message, Does.Contain("DeleteUnusedSymbol"));
        Assert.That(ex.Message, Does.Contain("ApplyDiff"));
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_TypeWithConstructor_PreferredTargetClass_ReturnsTypeSource()
    {
        SetSource("public class Order { public Order() { } public int Id; }", "MemberSourceCtorClass.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceCtorClass.cs", "Order", preferredTarget: PreferredTarget.@class);
        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.Source, Does.Contain("public int Id;"));
        Assert.That(message, Is.Null);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_TypeWithConstructor_Default_ReturnsTypeWithSelection()
    {
        SetSource("public class Order { public Order() { } public int Id; }", "MemberSourceCtorDefault.cs");

        var (outcome, message, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceCtorDefault.cs", "Order");
        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("class"));
        Assert.That(info.Selection?.Rule, Is.EqualTo(RoslynSentinel.Common.Resolution.SelectionRules.TypeOverOwnConstructor));
        Assert.That(message, Is.Null);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetMemberSource_PreferredTargetClass_NoTypeMatch_ReturnsMember()
    {
        SetSource("public class C { public void Run() { } }", "MemberSourceNoTypeMatch.cs");

        var (outcome, _, _, info) = await _symbolNavigationEngine.GetMemberSourceAsync("MemberSourceNoTypeMatch.cs", "Run", preferredTarget: PreferredTarget.@class);
        Assert.That(outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(info!.Kind, Is.EqualTo("method"));
    }

    [TestCase(0, 1)]
    [TestCase(1, 999)]
    [TestCase(3, 2)]
    public async Task WrapInUsing_LineRangeOutsideTheFile_ThrowsInvalidArgument(int startLine, int endLine)
    {
        SetSource(SnippetMissSource, "WrapUsingRange.cs");
        var semanticEngine = Support.Basic.TestEngines.SemanticRefactoringEngine(_workspaceManager);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
            await semanticEngine.WrapInUsingAsync("WrapUsingRange.cs", startLine, endLine, "d"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }
}
