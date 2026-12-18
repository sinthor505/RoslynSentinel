using Microsoft.CodeAnalysis;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

[Category("SemanticReplaceEngine")] // sentinel:auto-category
public class SemanticReplaceEngineTests
{
    private SemanticReplaceEngine CreateEngine(Solution solution)
    {
        var fakeManager = FakeWorkspaceManager.ReadOnly();
        fakeManager.SetTestSolution(solution);
        return new SemanticReplaceEngine(fakeManager);
    }

    private Solution CreateTestSolution(string sourceCode)
    {
        var workspace = new Microsoft.CodeAnalysis.AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Test", "Test", LanguageNames.CSharp)
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        var documentId = DocumentId.CreateNewId(projectId);
        solution = solution.AddDocument(documentId, "Test.cs", sourceCode);
        return solution;
    }

    private async Task<string?> GetDocCommentId(Solution solution, string symbolName)
    {
        var project = solution.Projects.First();
        var compilation = await project.GetCompilationAsync();
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers(symbolName).First();
        return symbol.GetDocumentationCommentId();
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithAutoProperty_ReturnsSymbol()
    {
        var code = "namespace Test; public class C { public bool IsSuccess { get; set; } }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Not.Null);
        Assert.That(resolvedSymbol!.Name, Is.EqualTo("IsSuccess"));
        Assert.That(resolvedSymbol.Kind, Is.EqualTo(SymbolKind.Property));
        Assert.That(error, Is.Null);
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithField_ReturnsSymbol()
    {
        var code = "namespace Test; public class C { public bool isSuccess; }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "isSuccess");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Not.Null);
        Assert.That(resolvedSymbol!.Name, Is.EqualTo("isSuccess"));
        Assert.That(resolvedSymbol.Kind, Is.EqualTo(SymbolKind.Field));
        Assert.That(error, Is.Null);
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithUnknownId_ReturnsNotFound()
    {
        var code = "namespace Test; public class C { public bool IsSuccess { get; set; } }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync("T:UnknownType");

        Assert.That(resolvedSymbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithNonBoolProperty_ReturnsInvalidArgument()
    {
        var code = "namespace Test; public class C { public int IsSuccess { get; set; } }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithCustomGetter_ReturnsTargetIneligible()
    {
        var code = "namespace Test; public class C { private bool _x; public bool IsSuccess { get => !_x; set => _x = !value; } }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithVirtualProperty_ReturnsTargetIneligible()
    {
        var code = "namespace Test; public class C { public virtual bool IsSuccess { get; set; } }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task ResolveBoolMemberAsync_WithExpressionBodiedProperty_ReturnsTargetIneligible()
    {
        var code = "namespace Test; public class C { private bool _y; public bool IsX => !_y; }";
        var solution = CreateTestSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsX");

        var (resolvedSymbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(resolvedSymbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    [Category("DeclarationInfo")] // sentinel:auto-category
    public void DescribeDeclaration_WithAutoPropertyNoInitializer_ReturnsCorrectInfo()
    {
        var code = "namespace Test; public class C { public bool IsSuccess { get; set; } }";
        var solution = CreateTestSolution(code);
        var project = solution.Projects.First();
        var compilation = project.GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers("IsSuccess").First();

        var info = SemanticReplaceEngine.DescribeDeclaration(symbol);

        Assert.That(info, Is.Not.Null);
        Assert.That(info!.FilePath, Is.EqualTo(symbol.DeclaringSyntaxReferences[0].SyntaxTree.FilePath));
        var text = symbol.DeclaringSyntaxReferences[0].SyntaxTree.GetText();
        Assert.That(text.ToString(info.IdentifierSpan), Is.EqualTo("IsSuccess"));
        Assert.That(info.InitializerValueSpan, Is.Null);
        Assert.That(info.InitializerText, Is.Null);
    }

    [Test]
    [Category("DeclarationInfo")] // sentinel:auto-category
    public void DescribeDeclaration_WithAutoPropertyWithInitializer_ReturnsCorrectInfo()
    {
        var code = "namespace Test; public class C { public bool IsSuccess { get; set; } = true; }";
        var solution = CreateTestSolution(code);
        var project = solution.Projects.First();
        var compilation = project.GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers("IsSuccess").First();

        var info = SemanticReplaceEngine.DescribeDeclaration(symbol);

        Assert.That(info, Is.Not.Null);
        Assert.That(info!.FilePath, Is.EqualTo(symbol.DeclaringSyntaxReferences[0].SyntaxTree.FilePath));
        var text = symbol.DeclaringSyntaxReferences[0].SyntaxTree.GetText();
        Assert.That(text.ToString(info.IdentifierSpan), Is.EqualTo("IsSuccess"));
        Assert.That(info.InitializerValueSpan, Is.Not.Null);
        Assert.That(info.InitializerText, Is.EqualTo("true"));
    }

    [Test]
    [Category("DeclarationInfo")] // sentinel:auto-category
    public void DescribeDeclaration_WithFieldNoInitializer_ReturnsCorrectInfo()
    {
        var code = "namespace Test; public class C { public bool isSuccess; }";
        var solution = CreateTestSolution(code);
        var project = solution.Projects.First();
        var compilation = project.GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers("isSuccess").First();

        var info = SemanticReplaceEngine.DescribeDeclaration(symbol);

        Assert.That(info, Is.Not.Null);
        Assert.That(info!.FilePath, Is.EqualTo(symbol.DeclaringSyntaxReferences[0].SyntaxTree.FilePath));
        var text = symbol.DeclaringSyntaxReferences[0].SyntaxTree.GetText();
        Assert.That(text.ToString(info.IdentifierSpan), Is.EqualTo("isSuccess"));
        Assert.That(info.InitializerValueSpan, Is.Null);
        Assert.That(info.InitializerText, Is.Null);
    }

    [TestCase("public bool IsSuccess { get; set; } = true;", "IsSuccess", "true")]
    [TestCase("public bool IsSuccess { get; set; }", "IsSuccess", null)]
    [TestCase("public bool isOk = false;", "isOk", "false")]
    [TestCase("public bool a = true, isOk = false;", "isOk", "false")]
    [TestCase("public bool isOk;", "isOk", null)]
    [Category("DeclarationInfo")] // sentinel:auto-category
    public void DescribeDeclaration_SpansPointAtIdentifierAndInitializerText(string member, string name, string? expectedInitializer)
    {
        var solution = CreateTestSolution($"namespace Test; public class C {{ {member} }}");
        var compilation = solution.Projects.First().GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers(name).First();

        var info = SemanticReplaceEngine.DescribeDeclaration(symbol);

        Assert.That(info, Is.Not.Null);
        var text = symbol.DeclaringSyntaxReferences[0].SyntaxTree.GetText();
        Assert.That(text.ToString(info!.IdentifierSpan), Is.EqualTo(name));
        Assert.That(info.InitializerText, Is.EqualTo(expectedInitializer));
        if (expectedInitializer is null)
        {
            Assert.That(info.InitializerValueSpan, Is.Null);
        }
        else
        {
            Assert.That(text.ToString(info.InitializerValueSpan!.Value), Is.EqualTo(expectedInitializer));
        }
    }

    [Test]
    [Category("DeclarationInfo")] // sentinel:auto-category
    public void DescribeDeclaration_WithFieldWithInitializer_ReturnsCorrectInfo()
    {
        var code = "namespace Test; public class C { public bool isSuccess = true; }";
        var solution = CreateTestSolution(code);
        var project = solution.Projects.First();
        var compilation = project.GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers("isSuccess").First();

        var info = SemanticReplaceEngine.DescribeDeclaration(symbol);

        Assert.That(info, Is.Not.Null);
        Assert.That(info!.FilePath, Is.EqualTo(symbol.DeclaringSyntaxReferences[0].SyntaxTree.FilePath));
        var text = symbol.DeclaringSyntaxReferences[0].SyntaxTree.GetText();
        Assert.That(text.ToString(info.IdentifierSpan), Is.EqualTo("isSuccess"));
        Assert.That(info.InitializerValueSpan, Is.Not.Null);
        Assert.That(info.InitializerText, Is.EqualTo("true"));
    }

    [TestCase("IsError", null)]
    [TestCase("", "must be a valid")]
    [TestCase("1abc", "must be a valid")]
    [TestCase("class", "must be a valid")]
    [TestCase("IsSuccess", "identical")]
    [TestCase("IsError2", "IsError2")]
    public void ValidateNewName_WithVariousInputs_ReturnsExpectedError(string newName, string? expectedErrorContent)
    {
        var code = "namespace Test; public class C { public bool IsSuccess { get; set; } public bool IsError2; }";
        var solution = CreateTestSolution(code);
        var project = solution.Projects.First();
        var compilation = project.GetCompilationAsync().Result;
        var symbol = compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == "C")
            .GetMembers("IsSuccess").First();

        var error = SemanticReplaceEngine.ValidateNewName(symbol, newName);

        if (expectedErrorContent == null)
        {
            Assert.That(error, Is.Null);
        }
        else
        {
            Assert.That(error, Is.Not.Null);
            Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(error.Message, Does.Contain(expectedErrorContent));
        }
    }

    // ---- CollectSitesAsync -------------------------------------------------------------------------------------

    private static string Source(params string[] lines) => string.Join("\n", lines);

    private static Solution CreateMultiDocumentSolution(params string[] sources)
    {
        var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Test", "Test", LanguageNames.CSharp)
            .AddMetadataReference(projectId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
        for (var i = 0; i < sources.Length; i++)
        {
            solution = solution.AddDocument(DocumentId.CreateNewId(projectId), $"Test{i}.cs", sources[i]);
        }

        return solution;
    }

    private static async Task<ISymbol> GetMemberSymbolAsync(Solution solution, string typeName, string memberName)
    {
        var compilation = await solution.Projects.First().GetCompilationAsync();
        return compilation!.GlobalNamespace
            .GetNamespaceMembers().First(n => n.Name == "Test")
            .GetTypeMembers().First(t => t.Name == typeName)
            .GetMembers(memberName).First();
    }

    /// <summary>Applies one file's edits to its original text, start descending then end descending (the documented application order).</summary>
    private static string ApplyEdits(string source, string filePath, IEnumerable<ReferenceEdit> edits)
    {
        var result = source;
        foreach (var edit in edits.Where(e => e.FilePath == filePath).OrderByDescending(e => e.Span.Start).ThenByDescending(e => e.Span.End))
        {
            result = result.Remove(edit.Span.Start, edit.Span.Length).Insert(edit.Span.Start, edit.NewText);
        }

        return result;
    }

    [Test]
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_OnlyTargetedClassIsTouched_AcrossTwoDocuments()
    {
        var types = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class B { public bool IsSuccess { get; set; } }");
        var usage = Source(
            "namespace Test;",
            "public class U",
            "{",
            "    public void M(A a, B b)",
            "    {",
            "        var x = a.IsSuccess;",
            "        var y = b.IsSuccess;",
            "        if (!b.IsSuccess) { }",
            "        b.IsSuccess = true;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(types, usage);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(sites.Select(s => s.Role), Is.EqualTo(new[] { SemanticReplaceRole.DeclarationInitializer, SemanticReplaceRole.Read }));
        Assert.That(ApplyEdits(types, "Test0.cs", edits), Is.EqualTo(types.Replace("A { public bool IsSuccess { get; set; }", "A { public bool IsError { get; set; } = true;")));
        Assert.That(ApplyEdits(usage, "Test1.cs", edits), Is.EqualTo(usage.Replace("var x = a.IsSuccess;", "var x = !a.IsError;")));
    }

    [Test]
    [Category("ReferenceEdit")] // sentinel:auto-category
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_AllRoles_ProduceExactEditsAndSites()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } = true; }",
            "public class U",
            "{",
            "    public void M(A r, bool a, bool b)",
            "    {",
            "        if (r.IsSuccess) { }",
            "        if (!r.IsSuccess) { }",
            "        r.IsSuccess = a && b;",
            "        r.IsSuccess = true;",
            "        var n = nameof(A.IsSuccess);",
            "        var o = new A { IsSuccess = true };",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        var actual = edits.OrderBy(e => e.Span.Start).Select(e => (code.Substring(e.Span.Start, e.Span.Length), e.NewText)).ToArray();
        var expected = new[]
        {
            ("IsSuccess", "IsError"), ("true", "false"),
            ("r.IsSuccess", "!r.IsError"),
            ("!r.IsSuccess", "r.IsError"),
            ("IsSuccess", "IsError"), ("a && b", "!(a && b)"),
            ("IsSuccess", "IsError"), ("true", "false"),
            ("IsSuccess", "IsError"),
            ("IsSuccess", "IsError"), ("true", "false"),
        };
        Assert.That(actual, Is.EqualTo(expected));

        Assert.That(sites.Select(s => s.Role), Is.EqualTo(new[]
        {
            SemanticReplaceRole.DeclarationInitializer,
            SemanticReplaceRole.Read,
            SemanticReplaceRole.NegatedRead,
            SemanticReplaceRole.WriteExpression,
            SemanticReplaceRole.WriteLiteral,
            SemanticReplaceRole.NameOf,
            SemanticReplaceRole.WriteLiteral,
        }));
        Assert.That(sites[0].Before, Is.EqualTo("IsSuccess { get; set; } = true"));
        Assert.That(sites[0].After, Is.EqualTo("IsError { get; set; } = false"));
        Assert.That(sites[3].Before, Is.EqualTo("r.IsSuccess = a && b"));
        Assert.That(sites[3].After, Is.EqualTo("r.IsError = !(a && b)"));
        Assert.That(sites.Select(s => s.Line), Is.EqualTo(new[] { 2, 7, 8, 9, 10, 11, 12 }));

        var expectedCode = Source(
            "namespace Test;",
            "public class A { public bool IsError { get; set; } = false; }",
            "public class U",
            "{",
            "    public void M(A r, bool a, bool b)",
            "    {",
            "        if (!r.IsError) { }",
            "        if (r.IsError) { }",
            "        r.IsError = !(a && b);",
            "        r.IsError = false;",
            "        var n = nameof(A.IsError);",
            "        var o = new A { IsError = false };",
            "    }",
            "}");
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(expectedCode));
    }

    [Test]
    [TestCase("public bool IsSuccess;", "public bool IsError = true;")]
    [TestCase("public bool IsSuccess { get; set; }", "public bool IsError { get; set; } = true;")]
    [TestCase("public bool IsSuccess { get; }", "public bool IsError { get; } = true;")]
    [TestCase("public static bool IsSuccess;", "public static bool IsError = true;")]
    [TestCase("public bool Other, IsSuccess, Last;", "public bool Other, IsError = true, Last;")]
    public async Task CollectSitesAsync_MemberWithoutInitializer_GetsTrueInitializer(string declaration, string expected)
    {
        var code = Source("namespace Test;", $"public class A {{ {declaration} }}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(code.Replace(declaration, expected)));
        Assert.That(sites.Single().After, Does.EndWith("= true").Or.EndWith("= true;"));
    }

    [Test]
    [TestCase("public struct A { public bool IsSuccess; }", "public struct A { public bool IsError; }", DefaultValueGap.StructWithoutConstructor)]
    [TestCase("public struct A { public bool IsSuccess { get; set; } }", "public struct A { public bool IsError { get; set; } }", DefaultValueGap.StructWithoutConstructor)]
    [TestCase("public struct A { public A(int i) { } public bool IsSuccess; }", "public struct A { public A(int i) { } public bool IsError = true; }", DefaultValueGap.StructDefaultInstance)]
    [TestCase("public struct A { public A() { } public bool IsSuccess = true; }", "public struct A { public A() { } public bool IsError = false; }", DefaultValueGap.StructDefaultInstance)]
    [TestCase("public record struct A(bool IsSuccess);", "public record struct A(bool IsError);", DefaultValueGap.StructDefaultInstance)]
    [TestCase("public record A(bool IsSuccess);", "public record A(bool IsError);", null)]
    [TestCase("public struct A { public static bool IsSuccess; }", "public struct A { public static bool IsError = true; }", null)]
    [TestCase("public class A { [System.ThreadStatic] public static bool IsSuccess; }", "public class A { [System.ThreadStatic] public static bool IsError; }", DefaultValueGap.ThreadStatic)]
    [TestCase("public class A { public extern bool IsSuccess { get; set; } }", "public class A { public extern bool IsError { get; set; } }", DefaultValueGap.InitializerNotAllowed)]
    public async Task CollectSitesAsync_DefaultValueNotFullyPreserved_IsReportedOnTheDeclarationSite(string declaration, string expected, DefaultValueGap? gap)
    {
        var code = Source("namespace Test;", declaration);
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(Source("namespace Test;", expected)));
        Assert.That(sites.Single().DefaultValueGap, Is.EqualTo(gap));
    }

    [Test]
    public async Task CollectSitesAsync_FieldAssignedInConstructor_InvertsTheWriteOnceAndAddsTheInitializer()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public readonly bool IsSuccess; public A(bool v) { if (v) { IsSuccess = true; } } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (_, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(Source(
            "namespace Test;",
            "public class A { public readonly bool IsError = true; public A(bool v) { if (v) { IsError = false; } } }")));
    }

    [Test]
    [TestCase("public static bool Copy = IsSuccess; public static bool IsSuccess;")]
    [TestCase("public static bool Copy = IsSuccess; public static bool IsSuccess = true;")]
    [TestCase("public static bool Copy { get; } = IsSuccess; public static bool IsSuccess { get; set; }")]
    [TestCase("public static bool Copy = Read(); public static bool IsSuccess; static bool Read() => IsSuccess;")]
    [TestCase("public static A Instance = new A(); public static bool IsSuccess; public bool Seen; A() { Seen = IsSuccess; }")]
    public async Task CollectSitesAsync_StaticReadBeforeInitialization_IsRefused(string members)
    {
        var code = Source("namespace Test;", $"public class A {{ {members} }}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (_, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(edits, Is.Empty);
    }

    [Test]
    [TestCase("public static bool IsSuccess; public static bool Copy = IsSuccess;")]
    [TestCase("public static System.Func<bool> Later = () => IsSuccess; public static bool IsSuccess;")]
    [TestCase("public static string Name = nameof(IsSuccess); public static bool IsSuccess;")]
    [TestCase("public bool Copy() => IsSuccess; public static bool IsSuccess;")]
    public async Task CollectSitesAsync_StaticReadAfterInitialization_IsAllowed(string members)
    {
        var code = Source("namespace Test;", $"public class A {{ {members} }}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (_, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(edits, Is.Not.Empty);
    }

    [Test]
    [Category("ReferenceEdit")] // sentinel:auto-category
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_NestedReferencesInsideWriteRhs_WrapInsteadOfReplace()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U",
            "{",
            "    public void M(A x, A y, bool c)",
            "    {",
            "        x.IsSuccess = !y.IsSuccess;",
            "        x.IsSuccess = y.IsSuccess && c;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        var expectedCode = Source(
            "namespace Test;",
            "public class A { public bool IsError { get; set; } = true; }",
            "public class U",
            "{",
            "    public void M(A x, A y, bool c)",
            "    {",
            "        x.IsError = !(y.IsError);",
            "        x.IsError = !(!y.IsError && c);",
            "    }",
            "}");
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(expectedCode));
        Assert.That(edits.Any(e => e.Span.Length == 0 && e.NewText == "!("), Is.True, "outer flip must be an insertion, never a replacement of the original RHS");
        var outerWrite = sites.First(s => s.Role == SemanticReplaceRole.WriteExpression);
        Assert.That(outerWrite.Before, Is.EqualTo("x.IsSuccess = !y.IsSuccess"));
        Assert.That(outerWrite.After, Is.EqualTo("x.IsError = !(y.IsError)"));
    }

    [Test]
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_UnsupportedSites_RefuseAtomicallyAndListEveryFileAndLine()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U",
            "{",
            "    public bool M(A x, bool y)",
            "    {",
            "        x.IsSuccess |= y;",
            "        return x.IsSuccess = true;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(edits, Is.Empty);
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("Test0.cs:7 - "));
        Assert.That(error.Message, Does.Contain("Test0.cs:8 - assignment used as a value is not supported"));
        Assert.That(sites.Count(s => s.UnsupportedReason is not null), Is.EqualTo(2));
    }

    [Test]
    public async Task CollectSitesAsync_NullConditionalAccess_IsUnsupported()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U { public bool? M(A? x) => x?.IsSuccess; }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (_, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(edits, Is.Empty);
        Assert.That(error!.Message, Does.Contain("Test0.cs:3 - null-conditional access"));
    }

    [Test]
    public async Task CollectSitesAsync_ReceiverOfMemberAccess_IsParenthesized()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U { public bool M(A x, bool y) { return x.IsSuccess.Equals(y); } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (_, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Does.Contain("return (!x.IsError).Equals(y);"));
    }

    [Test]
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_NonLiteralInitializer_IsFlippedAsExpression()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } = Compute(); static bool Compute() => true; }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Does.Contain("IsError { get; set; } = !Compute();"));
        Assert.That(sites.Single().Role, Is.EqualTo(SemanticReplaceRole.DeclarationInitializer));
    }

    [Test]
    public async Task CollectSitesAsync_CollidingNewName_ReturnsValidateNewNameError()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } public bool IsError { get; set; } }",
            "public class U { public bool M(A x) { return x.IsSuccess; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(sites, Is.Empty);
        Assert.That(edits, Is.Empty);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.Message, Does.Contain("collides"));
    }

    // ---- PlanInvertBooleanAsync ---------------------------------------------------------------------------------

    [Test]
    public async Task PlanInvertBooleanAsync_TwoClassFixtureTargetingOne_ReturnsChangesForTwoFiles()
    {
        var types = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class B { public bool IsSuccess { get; set; } }");
        var usage = Source(
            "namespace Test;",
            "public class U",
            "{",
            "    public void M(A a, B b)",
            "    {",
            "        var x = a.IsSuccess;",
            "        var y = b.IsSuccess;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(types, usage);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, changes, error) = await engine.PlanInvertBooleanAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(sites, Is.Not.Empty);
        Assert.That(changes.Count, Is.EqualTo(2));
        var test0 = changes.First(c => c.Key.Absolute.EndsWith("Test0.cs")).Value;
        Assert.That(test0, Is.EqualTo(Source(
            "namespace Test;",
            "public class A { public bool IsError { get; set; } = true; }",
            "public class B { public bool IsSuccess { get; set; } }")));
        var test1 = changes.First(c => c.Key.Absolute.EndsWith("Test1.cs")).Value;
        Assert.That(test1, Is.EqualTo(Source(
            "namespace Test;",
            "public class U",
            "{",
            "    public void M(A a, B b)",
            "    {",
            "        var x = !a.IsError;",
            "        var y = b.IsSuccess;",
            "    }",
            "}")));
    }

    [Test]
    public async Task PlanInvertBooleanAsync_FourSitesOneDocument_AppliesDescendingOrder()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U",
            "{",
            "    public void M(A x)",
            "    {",
            "        x.IsSuccess = true;",
            "        x.IsSuccess = false;",
            "        x.IsSuccess = !x.IsSuccess;",
            "        x.IsSuccess = !(x.IsSuccess || false);",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, changes, error) = await engine.PlanInvertBooleanAsync(symbol, "IsError");

        Assert.That(error, Is.Null);
        Assert.That(changes.Values.Single(), Is.EqualTo(Source(
            "namespace Test;",
            "public class A { public bool IsError { get; set; } = true; }",
            "public class U",
            "{",
            "    public void M(A x)",
            "    {",
            "        x.IsError = false;",
            "        x.IsError = true;",
            "        x.IsError = !(x.IsError);",
            "        x.IsError = !(!(!x.IsError || false));",
            "    }",
            "}")));
    }

    [Test]
    public async Task PlanInvertBooleanAsync_UnsupportedSite_ReturnsError()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } }",
            "public class U { public void M(A x) { x.IsSuccess |= true; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, changes, error) = await engine.PlanInvertBooleanAsync(symbol, "IsError");

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(changes, Is.Empty);
    }

    [Test]
    public async Task PlanInvertBooleanAsync_CollidingNewName_ReturnsError()
    {
        var code = Source(
            "namespace Test;",
            "public class A { public bool IsSuccess { get; set; } public bool IsError { get; set; } }",
            "public class U { public bool M(A x) { return x.IsSuccess; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "A", "IsSuccess");

        var (sites, changes, error) = await engine.PlanInvertBooleanAsync(symbol, "IsError");

        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(changes, Is.Empty);
    }

    // ---- InvertBooleanAndRenameAsync -------------------------------------------------------------------------------------

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_EndToEndSingleDocument_ReturnsFullNewText()
    {
        var code = Source(
            "namespace Test;",
            "public class C { public bool IsSuccess { get; set; } }",
            "public class Unrelated { public bool IsSuccess { get; init; } }",
            "public class U",
            "{",
            "    public void M(C c, bool a, bool b)",
            "    {",
            "        if (c.IsSuccess) { }",
            "        if (!c.IsSuccess) { }",
            "        c.IsSuccess = true;",
            "        c.IsSuccess = !c.IsSuccess;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var outcome = await engine.InvertBooleanAndRenameAsync(docCommentId!, "HasError");

        Assert.That(outcome.Error, Is.Null);
        Assert.That(outcome.Sites, Is.Not.Empty);
        Assert.That(outcome.Changes.Count, Is.EqualTo(1));
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(Source(
            "namespace Test;",
            "public class C { public bool HasError { get; set; } = true; }",
            "public class Unrelated { public bool IsSuccess { get; init; } }",
            "public class U",
            "{",
            "    public void M(C c, bool a, bool b)",
            "    {",
            "        if (!c.HasError) { }",
            "        if (c.HasError) { }",
            "        c.HasError = false;",
            "        c.HasError = !(c.HasError);",
            "    }",
            "}")));
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_UnknownDocCommentId_ReturnsNotFoundError()
    {
        var code = Source(
            "namespace Test;",
            "public class C { public bool IsSuccess { get; set; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);

        var outcome = await engine.InvertBooleanAndRenameAsync("T:Unknown", "IsError");

        Assert.That(outcome.Error, Is.Not.Null);
        Assert.That(outcome.Error!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(outcome.Sites, Is.Empty);
        Assert.That(outcome.Changes, Is.Empty);
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_NonBoolMember_ReturnsInvalidArgumentError()
    {
        var code = Source(
            "namespace Test;",
            "public class C { public int Value { get; set; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "Value");

        var outcome = await engine.InvertBooleanAndRenameAsync(docCommentId!, "NewValue");

        Assert.That(outcome.Error, Is.Not.Null);
        Assert.That(outcome.Error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(outcome.Sites, Is.Empty);
        Assert.That(outcome.Changes, Is.Empty);
    }

    // ---- Alias retarget: a computed inverse alias (get => !X) with newName = the sibling X -------------------------------

    private static readonly string[] AliasHeader =
    {
        "namespace Test;",
        "public class C",
        "{",
        "    private bool _isError;",
        "    public bool IsError { get => _isError; set => _isError = value; }",
        "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
        "}",
    };

    /// <summary>The alias type plus a usage class whose method M(C r, bool a, bool b) contains the given statements.</summary>
    private static string AliasUsage(params string[] statements)
    {
        var lines = AliasHeader
            .Concat(new[] { "public class U", "{", "    public void M(C r, bool a, bool b)", "    {" })
            .Concat(statements.Select(s => "        " + s))
            .Concat(new[] { "    }", "}" });
        return Source(lines.ToArray());
    }

    [TestCase("var x = r.IsSuccess;", "var x = !r.IsError;")]
    [TestCase("if (!r.IsSuccess) { }", "if (r.IsError) { }")]
    [TestCase("r.IsSuccess = true;", "r.IsError = false;")]
    [TestCase("r.IsSuccess = false;", "r.IsError = true;")]
    [TestCase("r.IsSuccess = a;", "r.IsError = !a;")]
    [TestCase("r.IsSuccess = a && b;", "r.IsError = !(a && b);")]
    [TestCase("var o = new C { IsSuccess = true };", "var o = new C { IsError = false };")]
    [TestCase("var o = new C { IsSuccess = a };", "var o = new C { IsError = !a };")]
    [TestCase("r.IsSuccess = !r.IsSuccess;", "r.IsError = !(r.IsError);")]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_AliasRetarget_RewritesUsageAndLeavesDeclarationUntouched(string before, string after)
    {
        var code = AliasUsage(before);
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var outcome = await engine.InvertBooleanAndRenameAsync(docCommentId!, "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(AliasUsage(after)));
    }

    [Test]
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_AliasRetarget_HasNoDeclarationSiteAndReportsRolesAndLines()
    {
        var code = AliasUsage(
            "var x = r.IsSuccess;",
            "if (!r.IsSuccess) { }",
            "r.IsSuccess = true;",
            "r.IsSuccess = a;");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null, error?.Message);
        Assert.That(sites.Select(s => s.Role), Is.EqualTo(new[]
        {
            SemanticReplaceRole.Read,
            SemanticReplaceRole.NegatedRead,
            SemanticReplaceRole.WriteLiteral,
            SemanticReplaceRole.WriteExpression,
        }));
        Assert.That(sites.Select(s => s.Line), Is.EqualTo(new[] { 12, 13, 14, 15 }));
        Assert.That(sites[0].Before, Is.EqualTo("r.IsSuccess"));
        Assert.That(sites[0].After, Is.EqualTo("!r.IsError"));
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(AliasUsage(
            "var x = !r.IsError;",
            "if (r.IsError) { }",
            "r.IsError = false;",
            "r.IsError = !a;")));
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_AliasRetarget_CrossFileUsageOnlyChangesTheUsageFile()
    {
        var declaration = Source(AliasHeader);
        var usage = Source(
            "namespace Test;",
            "public class U",
            "{",
            "    public bool M(C r)",
            "    {",
            "        if (r.IsSuccess) { return !r.IsSuccess; }",
            "        r.IsSuccess = false;",
            "        return r.IsError;",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(declaration, usage);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var outcome = await engine.InvertBooleanAndRenameAsync(docCommentId!, "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        Assert.That(outcome.Changes.Count, Is.EqualTo(1), "the alias declaration file must not be rewritten");
        Assert.That(outcome.Changes.Keys.Single().ToString(), Does.EndWith("Test1.cs"));
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(Source(
            "namespace Test;",
            "public class U",
            "{",
            "    public bool M(C r)",
            "    {",
            "        if (!r.IsError) { return r.IsError; }",
            "        r.IsError = true;",
            "        return r.IsError;",
            "    }",
            "}")));
    }

    [Test]
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_AliasRetarget_ReferenceInsideTheAliasDeclarationIsNotEdited()
    {
        var code = Source(
            "namespace Test;",
            "public class C",
            "{",
            "    private bool _isError;",
            "    public bool IsError { get => _isError; set => _isError = value; }",
            "    [System.Obsolete(nameof(IsSuccess))]",
            "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
            "}",
            "public class U { public bool M(C r) { return r.IsSuccess; } }");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "IsError");

        Assert.That(error, Is.Null, error?.Message);
        Assert.That(sites.Select(s => s.Role), Is.EqualTo(new[] { SemanticReplaceRole.Read }));
        Assert.That(ApplyEdits(code, "Test0.cs", edits), Is.EqualTo(code.Replace("return r.IsSuccess;", "return !r.IsError;")));
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_AliasRetarget_UnsupportedSiteRefusesAtomicallyWithFileAndLine()
    {
        var code = AliasUsage(
            "var x = r.IsSuccess;",
            "r.IsSuccess |= a;");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var outcome = await engine.InvertBooleanAndRenameAsync(docCommentId!, "IsError");

        Assert.That(outcome.Error, Is.Not.Null);
        Assert.That(outcome.Error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(outcome.Error.Message, Does.Contain("Test0.cs:13 - "));
        Assert.That(outcome.Changes, Is.Empty);
    }

    [Test]
    public async Task ResolveBoolMemberAsync_InverseAlias_PrivateBackingFieldNameIsAlsoAccepted()
    {
        var solution = CreateMultiDocumentSolution(Source(AliasHeader));
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (symbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!, "_isError");

        Assert.That(error, Is.Null, error?.Message);
        Assert.That(symbol, Is.Not.Null);
        Assert.That(symbol!.Name, Is.EqualTo("IsSuccess"));
        Assert.That(symbol.Kind, Is.EqualTo(SymbolKind.Property));
    }

    [TestCase("public bool IsSuccess { get { return !_isError; } set { _isError = !value; } }")]
    [TestCase("public bool IsSuccess { get => !this._isError; init => this._isError = !value; }")]
    [TestCase("public bool IsSuccess => !_isError;")]
    public async Task ResolveBoolMemberAsync_InverseAliasShapes_AreAcceptedForTheSiblingName(string aliasDeclaration)
    {
        var code = $"namespace Test; public class C {{ private bool _isError; {aliasDeclaration} }}";
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (symbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!, "_isError");

        Assert.That(error, Is.Null, error?.Message);
        Assert.That(symbol, Is.Not.Null);
        Assert.That(symbol!.Name, Is.EqualTo("IsSuccess"));
        Assert.That(symbol.Kind, Is.EqualTo(SymbolKind.Property));
    }

    [Test]
    public async Task ResolveBoolMemberAsync_InverseAliasWithoutNewName_IsRefusedAndNamesTheRetargetForm()
    {
        var solution = CreateMultiDocumentSolution(Source(AliasHeader));
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (symbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!);

        Assert.That(symbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("alias retarget"));
        Assert.That(error.Message, Does.Contain("'IsError'"));
    }

    [TestCase("public bool IsSuccess { get => _other; set => _other = value; }", "_other", "custom getter body")]
    [TestCase("public bool IsSuccess { get => !_other; set => _other = value; }", "_other", "custom getter body")]
    [TestCase("public bool IsSuccess { get => !_other && _third; set => _other = !value; }", "_other", "custom getter body")]
    [TestCase("public bool IsSuccess => _other;", "_other", "expression-bodied")]
    public async Task ResolveBoolMemberAsync_ComputedPropertyThatIsNotAnExactNegation_IsStillRefused(string aliasDeclaration, string newName, string expectedFragment)
    {
        var code = $"namespace Test; public class C {{ private bool _other; private bool _third; {aliasDeclaration} }}";
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (symbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!, newName);

        Assert.That(symbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain(expectedFragment));
        Assert.That(error.Message, Does.Contain("alias retarget"));
    }

    private static readonly string[] AliasWithUnrelatedMember =
    {
        "namespace Test;",
        "public class C",
        "{",
        "    private bool _isError;",
        "    public bool IsError { get => _isError; set => _isError = value; }",
        "    public bool Other { get; set; }",
        "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
        "}",
        "public class U { public bool M(C r) { return r.IsSuccess; } }",
    };

    [Test]
    public async Task ResolveBoolMemberAsync_InverseAliasWithUnrelatedNewName_IsRefusedWithTheRealSiblingNames()
    {
        var solution = CreateMultiDocumentSolution(Source(AliasWithUnrelatedMember));
        var engine = CreateEngine(solution);
        var docCommentId = await GetDocCommentId(solution, "IsSuccess");

        var (symbol, error) = await engine.ResolveBoolMemberAsync(docCommentId!, "Other");

        Assert.That(symbol, Is.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("'_isError'"));
        Assert.That(error.Message, Does.Contain("'IsError'"));
    }

    [Test]
    public async Task CollectSitesAsync_AliasRetarget_CollisionWithUnrelatedExistingMemberIsStillRejected()
    {
        var solution = CreateMultiDocumentSolution(Source(AliasWithUnrelatedMember));
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "Other");

        Assert.That(sites, Is.Empty);
        Assert.That(edits, Is.Empty);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.Message, Does.Contain("collides"));
    }

    [Test]
    public async Task ValidateNewName_InverseAlias_AcceptsTheSiblingsAndStillRejectsTheAliasOwnName()
    {
        var solution = CreateMultiDocumentSolution(Source(AliasHeader));
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        Assert.That(SemanticReplaceEngine.ValidateNewName(symbol, "IsError"), Is.Null);
        Assert.That(SemanticReplaceEngine.ValidateNewName(symbol, "_isError"), Is.Null);
        Assert.That(SemanticReplaceEngine.ValidateNewName(symbol, "IsSuccess")!.Message, Does.Contain("identical"));
    }

    [Test]
    public async Task CollectSitesAsync_AliasRetarget_PrivateFieldUsedFromOutsideContainingType_RefusesWithTargetIneligible()
    {
        var code = Source(
            "namespace Test;",
            "public class C",
            "{",
            "    private bool _isError;",
            "    public bool IsError { get => _isError; set => _isError = value; }",
            "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
            "}",
            "public class User",
            "{",
            "    public void M(C c)",
            "    {",
            "        if (c.IsSuccess) { }",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(code);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "_isError");

        Assert.That(sites, Is.Not.Empty);
        Assert.That(edits, Is.Empty);
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("Cannot retarget"));
        Assert.That(error.Message, Does.Contain("_isError"));
        Assert.That(error.Message, Does.Contain("not accessible"));
    }

    [Test]
    public async Task CollectSitesAsync_AliasRetarget_PrivateFieldFromDifferentFile_RefusesWithTargetIneligible()
    {
        var declaration = Source(
            "namespace Test;",
            "public class C",
            "{",
            "    private bool _isError;",
            "    public bool IsError { get => _isError; set => _isError = value; }",
            "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
            "}");
        var usage = Source(
            "namespace Test;",
            "public class User",
            "{",
            "    public void M(C c)",
            "    {",
            "        if (c.IsSuccess) { }",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(declaration, usage);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "_isError");

        Assert.That(sites, Is.Not.Empty);
        Assert.That(edits, Is.Empty);
        Assert.That(error, Is.Not.Null);
        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("Cannot retarget"));
        Assert.That(error.Message, Does.Contain("_isError"));
        Assert.That(error.Message, Does.Contain("not accessible"));
        Assert.That(error.Message, Does.Contain("Test1.cs"));
    }

    [Test]
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task CollectSitesAsync_AliasRetarget_PartialClassBothFiles_PrivateFieldRefSucceeds()
    {
        var part1 = Source(
            "namespace Test;",
            "public partial class C",
            "{",
            "    private bool _isError;",
            "    public bool IsError { get => _isError; set => _isError = value; }",
            "    public bool IsSuccess { get => !_isError; set => _isError = !value; }",
            "}");
        var part2 = Source(
            "namespace Test;",
            "public partial class C",
            "{",
            "    public void M()",
            "    {",
            "        if (IsSuccess) { }",
            "    }",
            "}");
        var solution = CreateMultiDocumentSolution(part1, part2);
        var engine = CreateEngine(solution);
        var symbol = await GetMemberSymbolAsync(solution, "C", "IsSuccess");

        var (sites, edits, error) = await engine.CollectSitesAsync(symbol, "_isError");

        Assert.That(error, Is.Null, error?.Message);
        Assert.That(edits, Is.Not.Empty);
        Assert.That(sites, Is.Not.Empty);
        Assert.That(sites.All(s => s.UnsupportedReason is null), Is.True);
        Assert.That(sites.Select(s => s.Role), Is.EqualTo(new[] { SemanticReplaceRole.Read }));
        Assert.That(sites.Select(s => s.FilePath), Is.EqualTo(new[] { "Test1.cs" }));
        Assert.That(ApplyEdits(part2, "Test1.cs", edits), Is.EqualTo(part2.Replace("if (IsSuccess)", "if (!_isError)")));
    }

    // ---- Record positional parameters -------------------------------------------------------------------------------------

    /// <summary>Compiles source as a library and returns its compiler errors (empty when it compiles).</summary>
    private static async Task<string[]> CompileErrorsAsync(string source)
    {
        var compilation = await CreateMultiDocumentSolution(source).Projects.First().GetCompilationAsync();
        var library = compilation!.WithOptions(new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return library.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordPositionalParameter_NamedArgumentReadAndWithWriteInvertAndCompile()
    {
        var code = Source(
            "namespace Test;",
            "public sealed record R(bool Success, int Count);",
            "public class U",
            "{",
            "    public R Make() => new R(Success: true, Count: 1);",
            "    public bool Read(R r) => r.Success;",
            "    public R Fail(R r) => r with { Success = false };",
            "}");
        Assert.That(await CompileErrorsAsync(code), Is.Empty);
        var engine = CreateEngine(CreateMultiDocumentSolution(code));

        var outcome = await engine.InvertBooleanAndRenameAsync("P:Test.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        var expected = Source(
            "namespace Test;",
            "public sealed record R(bool IsError, int Count);",
            "public class U",
            "{",
            "    public R Make() => new R(IsError: false, Count: 1);",
            "    public bool Read(R r) => !r.IsError;",
            "    public R Fail(R r) => r with { IsError = true };",
            "}");
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(expected));
        Assert.That(await CompileErrorsAsync(expected), Is.Empty);
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordPositionalParameterDefault_FlipsDefaultAndInRecordInitializerRead()
    {
        var code = Source(
            "namespace Test;",
            "public sealed record R(int Count, bool Success = true)",
            "{",
            "    public string Label { get; } = Success ? \"ok\" : \"bad\";",
            "}",
            "public class U",
            "{",
            "    public R Default() => new R(1);",
            "    public R Named() => new R(2, Success: false);",
            "}");
        Assert.That(await CompileErrorsAsync(code), Is.Empty);
        var engine = CreateEngine(CreateMultiDocumentSolution(code));

        var outcome = await engine.InvertBooleanAndRenameAsync("P:Test.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        var expected = Source(
            "namespace Test;",
            "public sealed record R(int Count, bool IsError = false)",
            "{",
            "    public string Label { get; } = !IsError ? \"ok\" : \"bad\";",
            "}",
            "public class U",
            "{",
            "    public R Default() => new R(1);",
            "    public R Named() => new R(2, IsError: true);",
            "}");
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(expected));
        Assert.That(await CompileErrorsAsync(expected), Is.Empty);
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordPositionalConstructorArguments_AreFlipped()
    {
        var code = Source(
            "namespace Test;",
            "public record R(bool Success, int Count);",
            "public record D(bool Flag) : R(Flag, 0);",
            "public class U",
            "{",
            "    public R Literal() => new R(true, 1);",
            "    public R Expression(bool a, bool b) => new R(a && b, 2);",
            "    public R Simple(bool a) => new R(a, 3);",
            "    public R TargetTyped() { R r = new(false, 4); return r; }",
            "    public R Nested(R other) => new R(other.Success, 5);",
            "}");
        Assert.That(await CompileErrorsAsync(code), Is.Empty);
        var engine = CreateEngine(CreateMultiDocumentSolution(code));

        var outcome = await engine.InvertBooleanAndRenameAsync("P:Test.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        var expected = Source(
            "namespace Test;",
            "public record R(bool IsError, int Count);",
            "public record D(bool Flag) : R(!Flag, 0);",
            "public class U",
            "{",
            "    public R Literal() => new R(false, 1);",
            "    public R Expression(bool a, bool b) => new R(!(a && b), 2);",
            "    public R Simple(bool a) => new R(!a, 3);",
            "    public R TargetTyped() { R r = new(true, 4); return r; }",
            "    public R Nested(R other) => new R(!(!other.IsError), 5);",
            "}");
        Assert.That(outcome.Changes.Values.Single(), Is.EqualTo(expected));
        Assert.That(await CompileErrorsAsync(expected), Is.Empty);
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    [Category("SemanticReplaceRole")] // sentinel:auto-category
    [Category("SemanticReplaceSite")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordDeconstructionAndPositionalPattern_RefuseWithFileAndLine()
    {
        var code = Source(
            "namespace Test;",
            "public sealed record R(bool Success, int Count);",
            "public class U",
            "{",
            "    public bool Read(R r) => r.Success;",
            "    public bool Split(R r) { var (ok, _) = r; return ok; }",
            "    public bool Match(R r) => r is R(true, _);",
            "    public bool Tuple((int, int) t) { var (a, b) = t; return a == b; }",
            "}");
        Assert.That(await CompileErrorsAsync(code), Is.Empty);
        var engine = CreateEngine(CreateMultiDocumentSolution(code));

        var outcome = await engine.InvertBooleanAndRenameAsync("P:Test.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Not.Null);
        Assert.That(outcome.Error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(outcome.Error.Message, Does.Contain("2 unsupported site(s)"));
        Assert.That(outcome.Error.Message, Does.Contain("Test0.cs:6 - deconstruction of 'R'"));
        Assert.That(outcome.Error.Message, Does.Contain("Test0.cs:7 - deconstruction of 'R'"));
        Assert.That(outcome.Changes, Is.Empty);
        var unsupported = outcome.Sites.Where(s => s.Role == SemanticReplaceRole.Unsupported).Select(s => s.Line).ToList();
        Assert.That(unsupported, Is.EqualTo(new[] { 6, 7 }));
    }

    /// <summary>
    /// Two projects: App (listed FIRST, so ResolveBoolMemberAsync resolves the id through App's compilation) referencing Lib, which
    /// declares the record. Mirrors RoslynSentinel.Tests -> RoslynSentinel.Common. Documents get absolute paths C:\fixture\{Lib,App}.cs.
    /// </summary>
    private static Solution CreateLibAndAppSolution(string libSource, string appSource)
    {
        var workspace = new AdhocWorkspace();
        var libId = ProjectId.CreateNewId();
        var appId = ProjectId.CreateNewId();
        var corlib = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var library = new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        return workspace.CurrentSolution
            .AddProject(ProjectInfo.Create(appId, VersionStamp.Create(), "App", "App", LanguageNames.CSharp, compilationOptions: library))
            .AddProject(ProjectInfo.Create(libId, VersionStamp.Create(), "Lib", "Lib", LanguageNames.CSharp, compilationOptions: library))
            .AddMetadataReference(appId, corlib)
            .AddMetadataReference(libId, corlib)
            .AddProjectReference(appId, new ProjectReference(libId))
            .AddDocument(DocumentId.CreateNewId(libId), "Lib.cs", libSource, filePath: @"C:\fixture\Lib.cs")
            .AddDocument(DocumentId.CreateNewId(appId), "App.cs", appSource, filePath: @"C:\fixture\App.cs");
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordInReferencedProject_NamedArgsWithCollectionExpressionsAreRewritten()
    {
        var lib = Source(
            "using System.Collections.Generic;",
            "namespace Lib;",
            "public record R(bool Success, List<string> Files, Dictionary<string, string> Failed, string Summary, bool InSync = false, string? Extra = null);");
        var app = Source(
            "using System.Collections.Generic;",
            "using System.Threading.Tasks;",
            "namespace App;",
            "public class U",
            "{",
            "    public async Task<Lib.R> MakeAsync(bool flag, string target)",
            "    {",
            "        await Task.Yield();",
            "        if (flag)",
            "        {",
            "            return new Lib.R(",
            "                Success: false,",
            "                Files: [],",
            "                Failed: new Dictionary<string, string> { [target] = \"blocked\" },",
            "                Summary: $\"Refused - {target}\");",
            "        }",
            "",
            "        return new Lib.R(Success: true, Files: [], Failed: [], Summary: \"ok\", Extra: target);",
            "    }",
            "",
            "    public bool Read(Lib.R r) => r.Success;",
            "}");
        var solution = CreateLibAndAppSolution(lib, app);
        foreach (var project in solution.Projects)
        {
            var errors = (await project.GetCompilationAsync())!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            Assert.That(errors, Is.Empty, project.Name);
        }

        var outcome = await CreateEngine(solution).InvertBooleanAndRenameAsync("P:Lib.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        var changes = outcome.Changes.ToDictionary(kv => Path.GetFileName((string)kv.Key), kv => kv.Value);
        Assert.That(changes["Lib.cs"], Is.EqualTo(lib.Replace("record R(bool Success,", "record R(bool IsError,")));
        Assert.That(changes["App.cs"], Is.EqualTo(app
            .Replace("Success: false,", "IsError: true,")
            .Replace("Success: true,", "IsError: false,")
            .Replace("r.Success;", "!r.IsError;")));
    }

    /// <summary>
    /// Like <see cref="CreateLibAndAppSolution"/>, but Lib is listed FIRST (so the target symbol is Lib's own source symbol) and each project
    /// gets its own corlib MetadataReference instance, so App binds Lib through a retargeting assembly whose symbols are different instances.
    /// That is the shape of a real solution where a dependent project resolves a different reference set than the declaring one.
    /// </summary>
    private static Solution CreateRetargetedLibAndAppSolution(string libSource, string appSource)
    {
        var workspace = new AdhocWorkspace();
        var libId = ProjectId.CreateNewId();
        var appId = ProjectId.CreateNewId();
        var library = new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
        return workspace.CurrentSolution
            .AddProject(ProjectInfo.Create(libId, VersionStamp.Create(), "Lib", "Lib", LanguageNames.CSharp, compilationOptions: library))
            .AddProject(ProjectInfo.Create(appId, VersionStamp.Create(), "App", "App", LanguageNames.CSharp, compilationOptions: library))
            .AddMetadataReference(libId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddMetadataReference(appId, MetadataReference.CreateFromFile(typeof(object).Assembly.Location))
            .AddProjectReference(appId, new ProjectReference(libId))
            .AddDocument(DocumentId.CreateNewId(libId), "Lib.cs", libSource, filePath: @"C:\fixture\Lib.cs")
            .AddDocument(DocumentId.CreateNewId(appId), "App.cs", appSource, filePath: @"C:\fixture\App.cs");
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordSeenThroughRetargetingAssembly_ConstructorCallsAreRewritten()
    {
        var lib = Source(
            "using System.Collections.Generic;",
            "namespace Lib;",
            "public record R(bool Success, List<string> Files, string Summary, bool InSync = false);");
        var app = Source(
            "using System.Collections.Generic;",
            "namespace App;",
            "public class U",
            "{",
            "    public Lib.R Named() => new Lib.R(Success: true, Files: [], Summary: \"ok\", InSync: true);",
            "    public Lib.R Positional(bool ok) => new Lib.R(ok, [], \"p\");",
            "    public Lib.R Typed() => new(false, new List<string>(), \"t\");",
            "    public bool Read(Lib.R r) => r.Success;",
            "}");
        var solution = CreateRetargetedLibAndAppSolution(lib, app);
        foreach (var project in solution.Projects)
        {
            var errors = (await project.GetCompilationAsync())!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error);
            Assert.That(errors, Is.Empty, project.Name);
        }

        // Precondition: App binds Lib's record through a different symbol instance than Lib's own (the live-solution shape).
        var libType = (await solution.Projects.Single(p => p.Name == "Lib").GetCompilationAsync())!.GetTypeByMetadataName("Lib.R");
        var appType = (await solution.Projects.Single(p => p.Name == "App").GetCompilationAsync())!.GetTypeByMetadataName("Lib.R");
        Assert.That(SymbolEqualityComparer.Default.Equals(libType, appType), Is.False, "fixture did not produce a retargeted view of Lib");

        var outcome = await CreateEngine(solution).InvertBooleanAndRenameAsync("P:Lib.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Null, outcome.Error?.Message);
        var changes = outcome.Changes.ToDictionary(kv => Path.GetFileName((string)kv.Key), kv => kv.Value);
        Assert.That(changes["Lib.cs"], Is.EqualTo(lib.Replace("record R(bool Success,", "record R(bool IsError,")));
        Assert.That(changes["App.cs"], Is.EqualTo(app
            .Replace("new Lib.R(Success: true,", "new Lib.R(IsError: false,")
            .Replace("new Lib.R(ok,", "new Lib.R(!ok,")
            .Replace("new(false,", "new(true,")
            .Replace("r.Success;", "!r.IsError;")));
    }

    [Test]
    [Category("SemanticReplaceOutcome")] // sentinel:auto-category
    public async Task InvertBooleanAndRenameAsync_RecordSeenThroughRetargetingAssembly_DeconstructionIsRefused()
    {
        var lib = Source(
            "namespace Lib;",
            "public record R(bool Success, int Count);");
        var app = Source(
            "namespace App;",
            "public class U",
            "{",
            "    public bool M(Lib.R r)",
            "    {",
            "        var (ok, _) = r;",
            "        return ok;",
            "    }",
            "}");
        var solution = CreateRetargetedLibAndAppSolution(lib, app);

        var outcome = await CreateEngine(solution).InvertBooleanAndRenameAsync("P:Lib.R.Success", "IsError");

        Assert.That(outcome.Error, Is.Not.Null);
        Assert.That(outcome.Error!.Message, Does.Contain("App.cs:6 - deconstruction of 'R'"));
    }
}
