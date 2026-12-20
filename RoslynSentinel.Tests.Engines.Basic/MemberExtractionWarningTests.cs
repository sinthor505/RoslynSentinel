using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Extraction;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The engine's non-fatal findings and the shared-state rule: a companion that a staying member still uses is kept in
/// the source marked Obsolete while the Impl copy is left clean; a mutable, static or creating-initializer field shared
/// by both classes refuses with the typed SharedMutableState reason, while a readonly field assigned from a constructor
/// parameter and a const field extract; an inactive conditional-compilation branch that mentions the class is reported
/// as a HashIfRegion warning at its directive line.
/// </summary>
[TestFixture]
public class MemberExtractionWarningTests
{
    private const string SharedCompanionSourceText = """
        public class S
        {
            public int M() => Helper() + 1;

            public int Keep() => Helper() * 2;

            private int Helper() => 3;
        }
        """;

    // No staying member uses Count, but it is not private, so the copy kept in the source is still marked and reported.
    private const string SharedPropertySourceText = """
        public class S
        {
            internal int Count { get; set; } = 3;

            public int M() => Count + 1;

            public int Keep() => 2;
        }
        """;

    // For target "Target" the default wrapper field name is "_target": here a member of the source already has it.
    private const string WrapperFieldMemberTakenSourceText = """
        public class S
        {
            private readonly object _target;

            public S(object target)
            {
                _target = target;
            }

            public int M() => 1;

            public int Keep() => _target.GetHashCode();
        }
        """;

    // A constructor parameter has the default wrapper field name.
    private const string WrapperFieldParameterTakenSourceText = """
        public class S
        {
            private readonly object _held;

            public S(object _target)
            {
                _held = _target;
            }

            public int M() => 1;

            public int Keep() => _held.GetHashCode();
        }
        """;

    private const string WrapperFieldFreeSourceText = """
        public class S
        {
            private readonly object _held;

            public S(object held)
            {
                _held = held;
            }

            public int M() => 1;

            public int Keep() => _held.GetHashCode();
        }
        """;

    private const string SharedInstanceFieldSourceText = """
        public class S
        {
            private int _count;

            public int M() => _count + 1;

            public int Keep() => _count * 2;
        }
        """;

    private const string SharedStaticFieldSourceText = """
        public class S
        {
            private static int _count;

            public int M() => _count + 1;

            public int Keep() => _count * 2;
        }
        """;

    private const string SharedReadonlyNewFieldSourceText = """
        using System.Collections.Generic;

        public class S
        {
            private readonly List<int> _items = new List<int>();

            public int M() => _items.Count + 1;

            public int Keep() => _items.Count * 2;
        }
        """;

    private const string SharedReadonlyParameterFieldSourceText = """
        public class S
        {
            private readonly int _seed;

            public S(int seed)
            {
                _seed = seed;
            }

            public int M() => _seed + 1;

            public int Keep() => _seed * 2;
        }
        """;

    private const string SharedConstFieldSourceText = """
        public class S
        {
            private const int Limit = 5;

            public int M() => Limit + 1;

            public int Keep() => Limit * 2;
        }
        """;

    private const string HashIfUndefinedSourceText = """
        public class S
        {
            public int M() => 1;

        #if SOMETHING_UNDEFINED
            public S Make() => new S();
        #endif

            public int Other() => 2;
        }
        """;

    // The #else branch is the inactive one here: SOMETHING_DEFINED is defined, so the #if branch is taken.
    private const string HashIfDefinedElseSourceText = """
        #define SOMETHING_DEFINED
        public class S
        {
            public int M() => 1;

        #if SOMETHING_DEFINED
            public int Active() => 2;
        #else
            public S Make() => new S();
        #endif
        }
        """;

    private static IEnumerable<TestCaseData> SharedMutableFieldCases()
    {
        yield return new TestCaseData(SharedInstanceFieldSourceText, true).SetName("MutableInstanceField_Refuses");
        yield return new TestCaseData(SharedStaticFieldSourceText, true).SetName("StaticField_Refuses");
        yield return new TestCaseData(SharedReadonlyNewFieldSourceText, true).SetName("ReadonlyCreatingInitializer_Refuses");
        yield return new TestCaseData(SharedReadonlyParameterFieldSourceText, false).SetName("ReadonlyAssignedFromConstructorParameter_Extracts");
        yield return new TestCaseData(SharedConstFieldSourceText, false).SetName("Const_Extracts");
    }

    private static IEnumerable<TestCaseData> HashIfRegionCases()
    {
        yield return new TestCaseData(HashIfUndefinedSourceText, "#if SOMETHING_UNDEFINED").SetName("InactiveIfBranch");
        yield return new TestCaseData(HashIfDefinedElseSourceText, "#else").SetName("InactiveElseBranch");
    }

    [Test]
    public async Task SharedCompanion_WarnsAndMarksObsolete()
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", SharedCompanionSourceText));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");
        var implPath = workspace.PathOf("SImpl.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct);

        var companions = result.Warnings.Where(w => w.Kind == ExtractionWarningKind.DuplicatedCompanion).ToList();
        Assert.That(companions, Has.Count.EqualTo(1));
        Assert.That(companions[0].MemberName, Is.EqualTo("Helper"));

        var texts = ChangeTexts(result);
        Assert.That(HasObsoleteAttribute(FindMethod(texts[sourcePath], "Helper")), Is.True,
            "the companion kept in the source for the staying caller must carry ObsoleteAttribute");
        Assert.That(HasObsoleteAttribute(FindMethod(texts[implPath], "Helper")), Is.False,
            "the Impl copy of the companion must not carry ObsoleteAttribute");
    }

    [Test]
    public async Task SharedProperty_NotUsedByStayingMember_WarnsAndMarksObsolete()
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", SharedPropertySourceText));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");
        var implPath = workspace.PathOf("SImpl.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct);

        var companions = result.Warnings.Where(w => w.Kind == ExtractionWarningKind.DuplicatedCompanion).ToList();
        Assert.That(companions, Has.Count.EqualTo(1));
        Assert.That(companions[0].MemberName, Is.EqualTo("Count"));

        var texts = ChangeTexts(result);
        Assert.That(HasObsoleteAttribute(FindProperty(texts[sourcePath], "Count")), Is.True,
            "the non-private property kept in the source must carry ObsoleteAttribute");
        Assert.That(HasObsoleteAttribute(FindProperty(texts[implPath], "Count")), Is.False,
            "the Impl copy of the property must not carry ObsoleteAttribute");
    }

    [TestCaseSource(nameof(WrapperFieldTakenCases))]
    public async Task WrapperFieldNameTaken_UsesFreshNameAndWarns(string sourceText)
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", sourceText));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "Target", ExtractionErrorPolicy.rejectAll, ct);

        var renamed = result.Warnings.Where(w => w.Kind == ExtractionWarningKind.WrapperFieldRenamed).ToList();
        Assert.That(renamed, Has.Count.EqualTo(1));
        var fieldName = renamed[0].MemberName;
        Assert.That(fieldName, Does.Match("^_target_[0-9a-z]{8}$"));
        Assert.That(renamed[0].Detail, Does.Contain("'_target'"));
        Assert.That(renamed[0].Detail, Does.Contain($"'{fieldName}'"));

        var source = SourceClass(ChangeTexts(result)[sourcePath]);
        var field = source.Members.OfType<FieldDeclarationSyntax>().Single(f => f.Declaration.Variables.Any(v => v.Identifier.Text == fieldName));
        Assert.That(field.Declaration.Type.ToString(), Is.EqualTo("Target"));
        var assignment = LastConstructorAssignment(source);
        Assert.That(assignment.Left.ToString(), Is.EqualTo(fieldName));
        Assert.That((assignment.Right as ObjectCreationExpressionSyntax)?.Type.ToString(), Is.EqualTo("Target"));

        await AssertAppliedCompilesAsync(s0, result, ct);
    }

    [Test]
    public async Task WrapperFieldNameFree_KeepsPlainNameWithoutWarning()
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", WrapperFieldFreeSourceText));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "Target", ExtractionErrorPolicy.rejectAll, ct);

        Assert.That(result.Warnings.Where(w => w.Kind == ExtractionWarningKind.WrapperFieldRenamed), Is.Empty);
        var source = SourceClass(ChangeTexts(result)[sourcePath]);
        Assert.That(source.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables).Select(v => v.Identifier.Text), Does.Contain("_target"));
        Assert.That(LastConstructorAssignment(source).Left.ToString(), Is.EqualTo("_target"));

        await AssertAppliedCompilesAsync(s0, result, ct);
    }

    private static IEnumerable<TestCaseData> WrapperFieldTakenCases()
    {
        yield return new TestCaseData(WrapperFieldMemberTakenSourceText).SetName("WrapperFieldTakenByMember");
        yield return new TestCaseData(WrapperFieldParameterTakenSourceText).SetName("WrapperFieldTakenByConstructorParameter");
    }

    private static ClassDeclarationSyntax SourceClass(string sourceText) =>
        CSharpSyntaxTree.ParseText(sourceText).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "S");

    private static AssignmentExpressionSyntax LastConstructorAssignment(ClassDeclarationSyntax cls)
    {
        var last = cls.Members.OfType<ConstructorDeclarationSyntax>().Single().Body!.Statements.Last();
        return (AssignmentExpressionSyntax)((ExpressionStatementSyntax)last).Expression;
    }

    // The change set applied to the original solution must compile without errors.
    private static async Task AssertAppliedCompilesAsync(Solution original, MemberExtractionResult result, CancellationToken ct)
    {
        var solution = original;
        var projectId = solution.Projects.Single().Id;
        foreach (var (path, text) in result.Changes)
        {
            var sourceText = SourceText.From(text.ToString());
            var documentId = solution.GetDocumentIdsWithFilePath(path.Absolute).SingleOrDefault();
            solution = documentId is null
                ? solution.AddDocument(DocumentId.CreateNewId(projectId), Path.GetFileName(path.Absolute), sourceText, filePath: path.Absolute)
                : solution.WithDocumentText(documentId, sourceText);
        }

        var compilation = await solution.Projects.Single().GetCompilationAsync(ct);
        var errors = compilation!.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(errors, Is.Empty, "the applied change set must compile without errors");
    }

    [TestCaseSource(nameof(SharedMutableFieldCases))]
    public async Task SharedMutableField_RefusesWithTypedReason(string sourceText, bool refuses)
    {
        // Pass cases share this method: the readonly-parameter and const fields are allowed by the shared-state rule.
        using var workspace = InMemoryWorkspace.Create(("S.cs", sourceText));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = new FilePathWrapper(workspace.PathOf("S.cs"));

        if (refuses)
        {
            var ex = await Assert.ThrowsAsync<ExtractionRefusedException>(async () =>
                await engine.ExtractAsync(sourcePath, "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct));
            Assert.That(ex!.Reason, Is.EqualTo(ExtractionRefusalReason.SharedMutableState));
        }
        else
        {
            await Assert.DoesNotThrowAsync(async () =>
                await engine.ExtractAsync(sourcePath, "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct));
        }
    }

    [TestCaseSource(nameof(HashIfRegionCases))]
    public async Task HashIfRegion_ReportedAsWarning(string sourceText, string directive)
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", sourceText));
        var ct = CancellationToken.None;
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct);

        // 1-based line of the directive in the source text, located by content so the expectation does not depend on the fixture layout.
        var expectedLine = Array.FindIndex(sourceText.Split('\n'), line => line.Trim() == directive) + 1;
        Assert.That(expectedLine, Is.GreaterThan(0), $"directive '{directive}' is in the fixture");

        var warnings = result.Warnings.Where(w => w.Kind == ExtractionWarningKind.HashIfRegion).ToList();
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0].FilePath.Absolute, Is.EqualTo(sourcePath));
        Assert.That(warnings[0].Line, Is.EqualTo(expectedLine));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PrivateNestedType_IsPrunedWhenDead_AndReportedWhenStillUsed(bool usedByStayingMember)
    {
        var keep = usedByStayingMember ? "public int Keep() => new State().Count;" : "public int Keep() => 2;";
        var sourceText = $$"""
            public class S
            {
                public int M()
                {
                    var state = new State();
                    state.Count = 1;
                    return state.Count;
                }

                {{keep}}

                private sealed class State
                {
                    public int Count;
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("S.cs", sourceText));
        var ct = CancellationToken.None;
        var s0 = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, ct);
        var engine = new MemberExtractionEngine(workspace.Manager);
        var sourcePath = workspace.PathOf("S.cs");

        var result = await engine.ExtractAsync(new FilePathWrapper(sourcePath), "S", new[] { "M" }, "SImpl", ExtractionErrorPolicy.rejectAll, ct);

        var texts = ChangeTexts(result);
        var sourceTypes = CSharpSyntaxTree.ParseText(texts[sourcePath]).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c => c.Identifier.Text == "State").ToList();
        var companions = result.Warnings.Where(w => w.Kind == ExtractionWarningKind.DuplicatedCompanion).Select(w => w.MemberName).ToList();
        Assert.That(texts[workspace.PathOf("SImpl.cs")], Does.Contain("class State"), "the extracted class needs its copy");
        Assert.That(sourceTypes, Has.Count.EqualTo(usedByStayingMember ? 1 : 0));
        Assert.That(companions, Is.EqualTo(usedByStayingMember ? new[] { "State" } : Array.Empty<string>()));
        Assert.That(sourceTypes.All(HasObsoleteAttribute), Is.True, "a copy kept in the source is marked");
        await AssertAppliedCompilesAsync(s0, result, ct);
    }

    private static Dictionary<string, string> ChangeTexts(MemberExtractionResult result)
    {
        var texts = new Dictionary<string, string>();
        foreach (var (path, text) in result.Changes)
        {
            texts[path.Absolute] = text.ToString();
        }

        return texts;
    }

    private static MethodDeclarationSyntax FindMethod(string sourceText, string name)
    {
        var root = CSharpSyntaxTree.ParseText(sourceText).GetRoot();
        return root.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == name);
    }

    private static PropertyDeclarationSyntax FindProperty(string sourceText, string name)
    {
        var root = CSharpSyntaxTree.ParseText(sourceText).GetRoot();
        return root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Single(p => p.Identifier.Text == name);
    }

    private static bool HasObsoleteAttribute(MemberDeclarationSyntax member) =>
        member.AttributeLists.SelectMany(list => list.Attributes)
            .Any(attribute => attribute.Name.ToString() is "Obsolete" or "ObsoleteAttribute" or "System.Obsolete");
}
