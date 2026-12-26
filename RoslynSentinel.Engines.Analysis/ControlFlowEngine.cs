using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Lookup;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Engines.Analysis;

public record ControlFlowSummary(string MethodName, bool AlwaysReturns, bool SometimesReturns, bool NeverReturns, List<string> ReturnPoints, List<string> ThrowPoints, int ExitPathCount);
public record DataFlowSummary(string MethodName, List<string> ReadBeforeAssignment, List<string> WrittenInside, List<string> ReadInside, List<string> WrittenOutside, List<string> CapturedVariables, List<string> DataFlowWarnings);

public record CoveringTest(string TestFile, string TestMethodName, int Line);

public record TestCoverageMap(
    string MethodName,
    List<string> BranchesToTest,
    List<CoveringTest> CoveringTests,
    bool HasAnyCoverage);

public record EnumSwitchGap(
    FilePathWrapper FilePath,
    int Line,
    string EnumTypeName,
    List<string> MissingMembers,
    string MethodName);

public class ControlFlowEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ControlFlowEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    /// <summary>
    /// Analyzes a method and returns a list of all logic paths that need test coverage.
    /// </summary>
    public async Task<PathCoverageReport> AnalyzePathCoverageAsync(FilePathWrapper filePath, string methodName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        // Get ALL overloads, not just the first one
        var methods = root?.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text == methodName)
            .ToList() ?? [];
        if (methods.Count == 0)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath);
        }

        var branches = new List<string>();

        // Analyze all overloads
        foreach (var method in methods)
        {
            if (method == null)
            {
                continue;
            }

            var ifs = method.DescendantNodes().OfType<IfStatementSyntax>();
            foreach (var ifNode in ifs)
            {
                branches.Add($"Condition: {ifNode.Condition} (True Path)");
                if (ifNode.Else != null)
                {
                    branches.Add($"Condition: {ifNode.Condition} (False Path)");
                }
            }

            var switches = method.DescendantNodes().OfType<SwitchStatementSyntax>();
            foreach (var sw in switches)
            {
                foreach (var section in sw.Sections)
                {
                    branches.Add($"Switch Case: {string.Join(", ", section.Labels)}");
                }
            }

            // Also handle ternary operators (ConditionalExpressionSyntax) for expression-bodied methods
            var ternaries = method.DescendantNodes().OfType<ConditionalExpressionSyntax>();
            foreach (var ternary in ternaries)
            {
                branches.Add($"Ternary: {ternary.Condition} (True Path)");
                branches.Add($"Ternary: {ternary.Condition} (False Path)");
            }
        }

        return new PathCoverageReport(methodName, branches);
    }

    // ── Enum Switch Exhaustiveness ─────────────────────────────────────────

    public async Task<List<EnumSwitchGap>> ScanNonExhaustiveEnumSwitchesAsync(
        string? filePath = null,
        string? projectName = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

        IEnumerable<Document?> documents;
        if (!string.IsNullOrEmpty(filePath))
        {
            documents = ScopedDocumentLookup.RequireDocuments(solution, filePath, null, ProjectNameMatch.Exact);
        }
        else if (!string.IsNullOrEmpty(projectName))
        {
            var proj = ProjectLookup.RequireProject(solution, projectName);
            documents = proj.Documents.Cast<Document?>();
        }
        else
        {
            documents = solution.Projects.SelectMany(p => p.Documents).Cast<Document?>();
        }

        var gaps = new List<EnumSwitchGap>();

        foreach (var doc in documents)
        {
            if (doc == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            var model = await doc.GetSemanticModelAsync(cancellationToken);
            if (model == null)
            {
                continue;
            }

            var docPath = doc.FilePath ?? doc.Name;

            foreach (var switchStmt in root.DescendantNodes().OfType<SwitchStatementSyntax>())
            {
                // Only interested in switches on enum types
                var switchType = model.GetTypeInfo(switchStmt.Expression, cancellationToken).Type;
                if (switchType == null || switchType.TypeKind != TypeKind.Enum)
                {
                    continue;
                }

                // Has a default label -> already handles unrecognized values
                bool hasDefault = switchStmt.Sections
                    .SelectMany(s => s.Labels)
                    .Any(l => l is DefaultSwitchLabelSyntax);
                if (hasDefault)
                {
                    continue;
                }

                // Collect all enum member names handled by the switch
                var handledNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var section in switchStmt.Sections)
                {
                    foreach (var label in section.Labels.OfType<CaseSwitchLabelSyntax>())
                    {
                        // The case expression might be: MyEnum.Active, or just Active
                        var caseSym = model.GetSymbolInfo(label.Value, cancellationToken).Symbol;
                        if (caseSym is IFieldSymbol field && field.ContainingType.Equals(switchType, SymbolEqualityComparer.Default))
                        {
                            handledNames.Add(field.Name);
                        }
                        else
                        {
                            // Fallback: last identifier in the expression
                            var id = label.Value.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().LastInOrderOrDefault();
                            if (id != null)
                            {
                                handledNames.Add(id.Identifier.Text);
                            }
                        }
                    }
                }

                // Collect all declared enum members
                var allMembers = switchType.GetMembers()
                    .OfType<IFieldSymbol>()
                    .Where(f => f.IsConst || f.IsStatic)
                    .Select(f => f.Name)
                    .ToList();

                var missing = allMembers.Where(m => !handledNames.Contains(m)).ToList();
                if (missing.Count == 0)
                {
                    continue;
                }

                var containingMethod = switchStmt.Ancestors().OfType<MethodDeclarationSyntax>()
                    .FirstInOrderOrDefault()?.Identifier.Text ?? "<top-level>";
                var line = switchStmt.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                gaps.Add(new EnumSwitchGap(docPath, line, switchType.Name, missing, containingMethod));
            }
        }

        return gaps;
    }

    // ── Test Coverage Mapping ─────────────────────────────────────────────────

    /// <summary>
    /// Extends path coverage analysis with a cross-reference to test methods that exercise
    /// the given production method. Finds tests by name convention (test method name contains
    /// the production method name) and by direct call-site presence in the test body.
    /// </summary>
    public async Task<TestCoverageMap> GetTestCoverageMapAsync(
        FilePathWrapper filePath,
        string methodName,
        CancellationToken cancellationToken = default)
    {
        var pathReport = await AnalyzePathCoverageAsync(filePath, methodName, cancellationToken);

        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var coveringTests = new List<CoveringTest>();

        var testDocs = solution.Projects
            .SelectMany(p => p.Documents)
            .Where(d => IsTestFile(d.FilePath));

        foreach (var doc in testDocs)
        {
            if (doc?.FilePath == null)
            {
                continue;
            }

            var root = await doc.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            foreach (var testMethod in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var testMethodName = testMethod.Identifier.Text;

                // Match 1: test method name contains the production method name (convention: DoFoo_WhenX_ReturnsY)
                bool nameMatch = testMethodName.Contains(methodName, StringComparison.OrdinalIgnoreCase);

                // Match 2: test body contains a direct call to the production method
                bool callMatch = !nameMatch && testMethod.Body != null &&
                    testMethod.Body.DescendantNodes()
                        .OfType<InvocationExpressionSyntax>()
                        .Any(inv =>
                        {
                            var callee = inv.Expression switch
                            {
                                MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
                                IdentifierNameSyntax id => id.Identifier.Text,
                                _ => null
                            };
                            return callee != null &&
                                   string.Equals(callee, methodName, StringComparison.OrdinalIgnoreCase);
                        });

                if (!nameMatch && !callMatch)
                {
                    continue;
                }

                // Confirm it has a test attribute ([Fact], [Test], [TestMethod], [Theory])
                bool hasTestAttr = testMethod.AttributeLists
                    .SelectMany(al => al.Attributes)
                    .Any(a =>
                    {
                        var name = a.Name.ToString().Split('.').LastInOrder();
                        return name is "Fact" or "Theory" or "Test" or "TestMethod" or "DataTestMethod";
                    });

                if (!hasTestAttr)
                {
                    continue;
                }

                var line = testMethod.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                coveringTests.Add(new CoveringTest(doc.FilePath, testMethodName, line));
            }
        }

        return new TestCoverageMap(
            methodName,
            pathReport.BranchesToTest,
            coveringTests.OrderBy(t => t.TestFile).ThenBy(t => t.Line).ToList(),
            coveringTests.Count > 0);
    }

    private static bool IsTestFile(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return false;
        }

        var name = Path.GetFileNameWithoutExtension(filePath);
        return name.EndsWith("Tests", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Test", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Spec", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Specs", StringComparison.OrdinalIgnoreCase)
            || filePath.Contains(Path.DirectorySeparatorChar + "Tests" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || filePath.Contains(Path.DirectorySeparatorChar + "test" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ControlFlowSummary> AnalyzeControlFlowAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        MethodDeclarationSyntax? method = null;
        if (contextSnippet != null)
        {
            var pos = SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var lookup) ? lookup.Matches.ExactlyOne().Start : -1;
            if (pos >= 0)
            {
                method = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0)).AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
            }
        }

        method ??= RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in '{filePath}'. Searched: method declarations in the file by name.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath, MissingTargetKinds.Method, methodName);
        }

        if (method.Body == null)
        {
            throw new TargetIneligibleException($"Method '{methodName}' in '{filePath}' has no body (abstract, extern or interface member), so control-flow analysis does not apply. Next: pick a method with a body.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new InvalidArgumentException($"Semantic model for '{filePath}' is unavailable.");
        }

        var flow = model.AnalyzeControlFlow(method.Body)!;

        var returnPoints = flow.ReturnStatements.Select(r => r.ToString().Trim()).ToList();
        var throwPoints = method.Body.DescendantNodes().OfType<ThrowStatementSyntax>().Select(t => t.ToString().Trim()).ToList();
        return new ControlFlowSummary(methodName, flow.EndPointIsReachable == false, flow.ReturnStatements.Length > 0, flow.ReturnStatements.Length == 0, returnPoints, throwPoints, flow.ExitPoints.Length);
    }

    public async Task<DataFlowSummary> AnalyzeDataFlowAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = (await document.GetSyntaxRootAsync(cancellationToken))!;
        var text = await document.GetTextAsync(cancellationToken);
        MethodDeclarationSyntax? method = null;
        if (contextSnippet != null)
        {
            var pos = SnippetLookup.TryResolve(text, contextSnippet, lineBefore, lineAfter, out var lookup) ? lookup.Matches.ExactlyOne().Start : -1;
            if (pos >= 0)
            {
                method = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0)).AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstInOrderOrDefault();
            }
        }

        method ??= RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(root.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.Identifier.Text == methodName).ToList(), "Method", methodName);
        if (method == null)
        {
            throw DeclarationNotFound.NotFound($"Method '{methodName}' not found in '{filePath}'. Searched: method declarations in the file by name.", "method", nameof(methodName), methodName, root.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.Text), filePath, MissingTargetKinds.Method, methodName);
        }

        if (method.Body == null)
        {
            throw new TargetIneligibleException($"Method '{methodName}' in '{filePath}' has no body (abstract, extern or interface member), so data-flow analysis does not apply. Next: pick a method with a body.");
        }

        var model = await document.GetSemanticModelAsync(cancellationToken);
        if (model == null)
        {
            throw new InvalidArgumentException($"Semantic model for '{filePath}' is unavailable.");
        }

        Microsoft.CodeAnalysis.DataFlowAnalysis flow;
        try
        {
            flow = model.AnalyzeDataFlow(method.Body)!;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new TargetIneligibleException($"Data-flow analysis of method '{methodName}' in '{filePath}' failed: the body may contain constructs the analysis does not support.");
        }

        var warnings = new List<string>();
        var writtenOnly = flow.WrittenInside.Except(flow.ReadInside).ToList();
        foreach (var v in writtenOnly)
        {
            warnings.Add($"'{v.Name}' is written but never read - possible dead assignment.");
        }

        return new DataFlowSummary(methodName, flow.ReadOutside.Select(s => s.Name).ToList(), flow.WrittenInside.Select(s => s.Name).ToList(), flow.ReadInside.Select(s => s.Name).ToList(), flow.WrittenOutside.Select(s => s.Name).ToList(), flow.Captured.Select(s => s.Name).ToList(), warnings);
    }
}
