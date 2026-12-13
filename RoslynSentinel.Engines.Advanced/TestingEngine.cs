using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Advanced;

public record TestScaffoldResult(
    string ClassName,
    string TestClassName,
    string Namespace,
    string SourceCode,
    string? Error = null
) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, FailureCode);

    // The error code of this result; null when it is not an error. The generated text is SourceCode.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? FailureCode : null;

    // The one fallback shared by Status and Code (see docs/known-exception-code-uses.txt).
    private string FailureCode => ErrorCode ?? ToolErrorCode.Exception;

    // Cause of Error when it is not an internal fault; null means Exception.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}

public class TestingEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public TestingEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public async Task<TestComplexityReport> CalculateComplexityAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException("Could not parse syntax root.");

        var methodMatches = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == methodName).ToList();
        var methodNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(methodMatches, "Method", methodName) ?? throw new ToolNotFoundException($"Method {methodName} not found." + " " + RoslynSentinel.Engines.Basic.DeclarationNotFoundDetail.Build("method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath.ToString()), MissingTargetKinds.Method, methodName);
        var conditionals = new List<string>();
        int complexity = 1;

        var descendants = methodNode.DescendantNodes().ToList();

        complexity += descendants.OfType<IfStatementSyntax>().Count();
        complexity += descendants.OfType<WhileStatementSyntax>().Count();
        complexity += descendants.OfType<ForStatementSyntax>().Count();
        complexity += descendants.OfType<ForEachStatementSyntax>().Count();
        complexity += descendants.OfType<CaseSwitchLabelSyntax>().Count();
        complexity += descendants.OfType<CatchClauseSyntax>().Count();
        complexity += descendants.OfType<ConditionalExpressionSyntax>().Count();
        complexity += descendants.OfType<BinaryExpressionSyntax>().Count(b => b.IsKind(SyntaxKind.LogicalAndExpression) || b.IsKind(SyntaxKind.LogicalOrExpression));

        var ifs = descendants.OfType<IfStatementSyntax>().Select(i => i.Condition.ToString());
        var switches = descendants.OfType<SwitchStatementSyntax>().Select(s => s.Expression.ToString());

        conditionals.AddRange(ifs.Select(c => $"If ({c}) is true/false"));
        conditionals.AddRange(switches.Select(s => $"Switch ({s}) covers all cases"));

        return new TestComplexityReport(methodName, complexity, conditionals);
    }

    public async Task<TestSkeletonReport> GenerateTestSkeletonAsync(FilePathWrapper filePath, string className, string framework = "NUnit", CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) ?? throw new InvalidOperationException($"Could not parse syntax root for file: {filePath}");

        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className) ?? throw new ToolNotFoundException($"Class {className} not found in file: {filePath}." + " " + RoslynSentinel.Engines.Basic.DeclarationNotFoundDetail.Build("class", nameof(className), className, root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text), filePath.ToString()), MissingTargetKinds.Class, className);
        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString() ?? "Global";
        var publicMethods = classNode.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword)));

        var testClassName = $"{className}Tests";
        var testFilePath = Path.Combine(Path.GetDirectoryName(filePath)!, $"{testClassName}.cs");

        var frameworkLower = framework.ToLowerInvariant();
        var testAttribute = frameworkLower switch
        {
            "nunit" => "[Test]",
            "mstest" => "[TestMethod]",
            _ => "[Fact]"   // default: xunit
        };
        var classAttribute = frameworkLower switch
        {
            "nunit" => "[TestFixture]",
            "mstest" => "[TestClass]",
            _ => ""
        };

        var sb = new StringBuilder();
        sb.AppendLine("using System;");
        if (frameworkLower == "nunit")
        {
            sb.AppendLine("using NUnit.Framework;");
        }

        if (frameworkLower == "xunit")
        {
            sb.AppendLine("using Xunit;");
        }

        if (frameworkLower == "mstest")
        {
            sb.AppendLine("using Microsoft.VisualStudio.TestTools.UnitTesting;");
        }

        sb.AppendLine($"using {ns};");
        sb.AppendLine();
        sb.AppendLine($"namespace {ns}.Tests");
        sb.AppendLine("{");

        if (!string.IsNullOrEmpty(classAttribute))
        {
            sb.AppendLine($"    {classAttribute}");
        }

        sb.AppendLine($"    public class {testClassName}");
        sb.AppendLine("    {");

        foreach (var method in publicMethods)
        {
            var testName = $"{method.Identifier.Text}_Should_ReturnExpectedResult_When_ValidInput";
            bool isAsync = method.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword));
            bool returnsTask = method.ReturnType.ToString().StartsWith("Task");
            bool needsAsync = isAsync || returnsTask;
            sb.AppendLine($"        {testAttribute}");
            sb.AppendLine(needsAsync
                ? $"        public async Task {testName}()"
                : $"        public void {testName}()");
            sb.AppendLine("        {");
            sb.AppendLine("            // Arrange");
            sb.AppendLine("            ");
            sb.AppendLine("            // Act");
            sb.AppendLine("            ");
            sb.AppendLine("            // Assert");
            if (frameworkLower == "nunit")
            {
                sb.AppendLine("            Assert.Fail(\"Test not implemented\");");
            }

            if (frameworkLower == "xunit")
            {
                sb.AppendLine("            Assert.True(false, \"Test not implemented\");");
            }

            if (frameworkLower == "mstest")
            {
                sb.AppendLine("            Assert.Fail(\"Test not implemented\");");
            }

            sb.AppendLine("        }");
            sb.AppendLine();
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        return new TestSkeletonReport(testFilePath, sb.ToString());
    }

    public async Task<TestScaffoldResult> GenerateTestScaffoldAsync(FilePathWrapper filePath, string className, string framework = "NUnit", CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            return new TestScaffoldResult(className, $"{className}Tests", "Global.Tests", "", "Could not parse syntax root.");
        }

        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);

        if (classNode == null)
        {
            throw new ToolNotFoundException($"Class '{className}' not found in {Path.GetFileName(filePath)}. " + RoslynSentinel.Engines.Basic.DeclarationNotFoundDetail.Build("class", nameof(className), className, root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(classDecl => classDecl.Identifier.Text), filePath.ToString()), MissingTargetKinds.Class, className);
        }

        var ns = classNode.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstInOrderOrDefault()?.Name.ToString() ?? "Global";
        var testClassName = $"{className}Tests";
        var testNamespace = $"{ns}.Tests";

        var ctorParams = classNode.Members
            .OfType<ConstructorDeclarationSyntax>()
            .FirstInOrderOrDefault()?.ParameterList.Parameters.ToList() ?? new List<ParameterSyntax>();

        var interfaceParams = ctorParams
            .Where(p =>
            {
                var typeName = p.Type?.ToString() ?? "";
                var baseName = typeName.Contains('<') ? typeName[..typeName.IndexOf('<')] : typeName;
                return baseName.Length > 1 && baseName[0] == 'I' && char.IsUpper(baseName[1]);
            })
            .ToList();

        var publicMethods = classNode.Members.OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                     && !m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)))
            .ToList();

        // Same mapping as GenerateTestSkeletonAsync; an unknown value falls back to xUnit there too. Moq is used for the mocks in all three.
        var frameworkLower = framework.ToLowerInvariant();
        var isNUnit = frameworkLower == "nunit";
        var isMsTest = frameworkLower == "mstest";
        var usesSetUpMethod = isNUnit || isMsTest;
        var testAttribute = isNUnit ? "[Test]" : isMsTest ? "[TestMethod]" : "[Fact]";
        var classAttribute = isNUnit ? "[TestFixture]" : isMsTest ? "[TestClass]" : "";
        var setUpAttribute = isNUnit ? "[SetUp]" : "[TestInitialize]";
        var frameworkUsing = isNUnit ? "using NUnit.Framework;"
            : isMsTest ? "using Microsoft.VisualStudio.TestTools.UnitTesting;"
            : "using Xunit;";

        var sb = new StringBuilder();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine("using Moq;");
        sb.AppendLine(frameworkUsing);
        sb.AppendLine($"using {ns};");
        sb.AppendLine();
        sb.AppendLine($"namespace {testNamespace}");
        sb.AppendLine("{");
        if (classAttribute.Length > 0)
        {
            sb.AppendLine($"    {classAttribute}");
        }

        sb.AppendLine($"    public class {testClassName}");
        sb.AppendLine("    {");

        foreach (var param in interfaceParams)
        {
            var typeName = param.Type!.ToString().TrimEnd('?');
            sb.AppendLine($"        private Mock<{typeName}> {GetMockFieldName(typeName)} = null!;");
        }
        sb.AppendLine($"        private {className} _sut = null!;");
        sb.AppendLine();

        // NUnit/MSTest build the mocks and system under test in a setup method; xUnit does it in the constructor.
        if (usesSetUpMethod)
        {
            sb.AppendLine($"        {setUpAttribute}");
            sb.AppendLine("        public void SetUp()");
        }
        else
        {
            sb.AppendLine($"        public {testClassName}()");
        }

        sb.AppendLine("        {");
        foreach (var param in interfaceParams)
        {
            var typeName = param.Type!.ToString().TrimEnd('?');
            sb.AppendLine($"            {GetMockFieldName(typeName)} = new Mock<{typeName}>();");
        }
        var mockArgs = string.Join(", ", interfaceParams.Select(p => $"{GetMockFieldName(p.Type!.ToString().TrimEnd('?'))}.Object"));
        sb.AppendLine($"            _sut = new {className}({mockArgs});");
        sb.AppendLine("        }");
        sb.AppendLine();

        var methodNameCounts = publicMethods.GroupBy(m => m.Identifier.Text)
            .ToDictionary(g => g.Key, g => g.Count());
        var methodNameUsage = new Dictionary<string, int>();

        foreach (var method in publicMethods)
        {
            var methodName = method.Identifier.Text;
            methodNameUsage.TryGetValue(methodName, out var usageCount);
            methodNameUsage[methodName] = usageCount + 1;

            var testName = methodNameCounts[methodName] > 1
                ? $"{methodName}_Overload{methodNameUsage[methodName]}_ShouldBehaveCorrectly"
                : $"{methodName}_ShouldBehaveCorrectly";

            bool isAsync = method.Modifiers.Any(m => m.IsKind(SyntaxKind.AsyncKeyword));
            bool returnsTask = method.ReturnType.ToString().StartsWith("Task");
            bool needsAsync = isAsync || returnsTask;

            sb.AppendLine($"        {testAttribute}");
            sb.AppendLine(needsAsync
                ? $"        public async Task {testName}()"
                : $"        public void {testName}()");
            sb.AppendLine("        {");
            sb.AppendLine("            // Arrange");
            sb.AppendLine();
            sb.AppendLine("            // Act");
            sb.AppendLine();
            sb.AppendLine("            // Assert");
            sb.AppendLine("            throw new NotImplementedException();");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");

        return new TestScaffoldResult(className, testClassName, testNamespace, sb.ToString());
    }

    private static string GetMockFieldName(string typeName)
    {
        var baseName = typeName.Contains('<') ? typeName[..typeName.IndexOf('<')] : typeName;
        var withoutI = baseName.Length > 1 && char.IsUpper(baseName[1]) ? baseName[1..] : baseName;
        return $"_mock{withoutI}";
    }

    public async Task<DocumentEditResult> AddBenchmarkStubAsync(FilePathWrapper filePath, string className, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            // TODO: names ListAll unconditionally: AddBenchmarkStub is not on the lean ModelEval surface (plan_modeleval_lean_tool_surface Step 2d); make it surface-aware if that changes
            throw new ToolInvalidArgumentException($"Syntax root could not be read for '{filePath}'. Searched: the document's syntax tree. Next: confirm the file is in the loaded solution with {ToolCallHint.Call("ListAll")}, then retry.");
        }

        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>(), "Class", className);
        if (classNode == null)
        {
            throw new ToolNotFoundException($"Class '{className}' not found in '{filePath}'." + " " + RoslynSentinel.Engines.Basic.DeclarationNotFoundDetail.Build("class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString()), MissingTargetKinds.Class, className);
        }
        bool isStaticClass = classNode.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword));

        var sb = new StringBuilder();
        sb.AppendLine("using BenchmarkDotNet.Attributes;");
        sb.AppendLine();
        sb.AppendLine($"public class {className}Benchmarks");
        sb.AppendLine("{");
        if (isStaticClass)
        {
            sb.AppendLine("    [Benchmark]");
            sb.AppendLine($"    public void Benchmark_{methodName}() => {className}.{methodName}();");
        }
        else
        {
            sb.AppendLine($"    private readonly {className} _instance = new();");
            sb.AppendLine();
            sb.AppendLine("    [Benchmark]");
            sb.AppendLine($"    public void Benchmark_{methodName}() => _instance.{methodName}();");
        }
        sb.AppendLine("}");

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Benchmark stub generated for {className}.{methodName}.",
            UpdatedText = sb.ToString()
        };
    }
}
