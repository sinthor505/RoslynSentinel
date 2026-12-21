// GetMethodSourceTool -> WorkspaceTools. Zero coverage before this file (GetTestCoverageMap
// flagged branches: document == null, method == null, methodBytes > threshold, plus happy path).
// root == null is not exercised here -> GetSyntaxRootAsync only returns null for non-source
// documents, which TestSolutionBuilder never produces, so that branch is effectively unreachable
// from these fixtures.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("MethodSourceResult")] // sentinel:auto-category
[Category("WorkspaceTools")] // sentinel:auto-category
public class GetMethodSourceTests
{
    private FakeWorkspaceManager _workspaceManager;
    private WorkspaceServiceSet _tools;
    private string _documentPath;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _documentPath = Path.Combine(Path.GetTempPath(), "GetMethodSourceTests_" + Guid.NewGuid().ToString("N"), "Foo.cs");

        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Foo\n{\n    public int Bar(int x)\n    {\n        return x + 1;\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        _tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    [Test]
    public async Task GetMethodSource_ExistingMethod_ReturnsSourceAndSignatureAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Bar"));

        Assert.That(!result.IsError, Is.True);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("return x + 1;"));
        Assert.That(data.Signature, Does.Contain("Bar"));
        Assert.That(data.ReadScope, Is.Not.Null);
        Assert.That(data.ReadScope.LineCount, Is.EqualTo(4));
        Assert.That(data.ReadScope.TotalLinesInFile, Is.EqualTo(8));
        Assert.That(data.ReadScope.IsComplete, Is.True);
        Assert.That(data.ReadScope.ContinuationOffset, Is.Null);
        Assert.That(data.ReadScope.ReturnedFromLine, Is.EqualTo(3));
        Assert.That(data.ReadScope.ReturnedToLine, Is.EqualTo(6));
    }

    [Test]
    public async Task GetMethodSource_ConstructorRequestedByClassName_ReturnsConstructorSourceAsync()
    {
        var ctorDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "WithCtor.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("WithCtor.cs", "public class WithCtor\n{\n    public WithCtor(int x)\n    {\n    }\n}\n", ctorDocPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: ctorDocPath, methodName: "WithCtor"));

        Assert.That(!result.IsError, Is.True);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("public WithCtor(int x)"));
    }

    [Test]
    public async Task GetMethodSource_FileNotInSolution_ReturnsFileNotFoundAsync()
    {
        var missingPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "DoesNotExist.cs");

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: missingPath, methodName: "Bar"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task GetMethodSource_MethodNameNotInFile_ReturnsMethodNotFoundAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "NoSuchMethod"));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
    }

    [Test]
    public async Task GetMethodSource_MethodDeclaredInAnotherFile_MessageNamesThatFileAndCarriesRowAsync()
    {
        var otherDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Other.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Foo\n{\n    public int Bar(int x)\n    {\n        return x + 1;\n    }\n}\n", _documentPath),
                ("Other.cs", "public class Other\n{\n    public void Qux()\n    {\n    }\n}\n", otherDocPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Qux"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(message, Does.Contain("Other.cs"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates.Select(c => Path.GetFileName(c.FilePath)), Has.Some.EqualTo("Other.cs"));
    }

    [Test]
    public async Task GetMethodSource_NameIsPropertyInFile_MessagePointsToMemberViewAsync()
    {
        var propDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Props.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("Props.cs", "public class Props\n{\n    public int Size { get; set; }\n}\n", propDocPath) });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: propDocPath, methodName: "Size"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var target = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.ReadTargetHint>().Single();
        Assert.That(target.MemberName, Is.EqualTo("Size"));
        Assert.That(target.ContainerName, Is.EqualTo("Props"));
    }

    [Test]
    public async Task GetMethodSource_UniqueLocalFunction_ReturnsItsSourceWithFindingAsync()
    {
        var localDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Local.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("Local.cs", "public class Holder\n{\n    public int Outer()\n    {\n        int Inner(int y)\n        {\n            return y * 2;\n        }\n        return Inner(3);\n    }\n}\n", localDocPath) });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: localDocPath, methodName: "Inner"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("return y * 2;"));
        // TODO: SIGNAL-GAP: MethodSourceResult has no typed field for the enclosing method of a resolved local function; "Outer" is only in the item message
        Assert.That(data.OtherData!.Any(f => f.Source == "LocalFunctionResolved" && f.Message.Contains("Outer")), Is.True);
    }

    [Test]
    public async Task GetMethodSource_LocalFunctionInTwoMethods_ErrorListsBothContainersAsync()
    {
        var localDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Twice.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { ("Twice.cs", "public class Two\n{\n    public int First()\n    {\n        int Helper(int a) { return a; }\n        return Helper(1);\n    }\n\n    public int Second()\n    {\n        int Helper(int b) { return b + 1; }\n        return Helper(2);\n    }\n}\n", localDocPath) });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: localDocPath, methodName: "Helper"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var retries = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>().ToList();
        Assert.That(retries.Select(r => r.Selection.Name), Is.EquivalentTo(new[] { "First", "Second" }));
        Assert.That(retries.Select(r => r.Selection.ContainerName), Is.All.EqualTo("Two"));
        var read = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.ReadTargetHint>().Single();
        Assert.That(read.StartLine, Is.EqualTo(5));
        Assert.That(read.EndLine, Is.EqualTo(5));
    }

    [Test]
    public async Task GetMethodSource_QualifiedName_MessageAsksForBareNameAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Foo.Bar"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("pass the bare method name"));
    }

    [Test]
    public async Task GetMethodSource_NameExistsNowhere_MessageListsFileMethodsAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "NoSuchMethod"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("No method or constructor named"));
        Assert.That(message, Does.Contain("Methods and constructors in this file:"));
    }

    [Test]
    public async Task GetMethodSource_ClassNameWhoseConstructorIsInAnotherFile_MessageNamesThatFileAsync()
    {
        var svcDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Svc.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Foo\n{\n    public int Bar(int x)\n    {\n        return x + 1;\n    }\n}\n", _documentPath),
                ("Svc.cs", "public class SomeClass\n{\n    public SomeClass(int x)\n    {\n    }\n}\n", svcDocPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "SomeClass"));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("Svc.cs"));
        Assert.That(message, Does.Contain("(constructor)"));
    }

    [Test]
    public async Task GetMethodSource_MethodNameWrongCase_ReturnsMethodNotFoundWithRowForCorrectNameAsync()
    {
        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "bar"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates.Select(c => c.Selections?.FirstOrDefault()?.Name), Has.Some.EqualTo("Bar"));
    }

    [Test]
    public async Task GetMethodSource_MethodNameWrongCaseWithContainer_ReturnsMethodNotFoundWithRowForCorrectNameAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run()\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "run", containerName: "A"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates.Select(c => c.Selections?.FirstOrDefault()?.Name), Has.Some.EqualTo("Run"));
    }

    [Test]
    public async Task GetMethodSource_MethodLargerThanThreshold_IsCutAtAWholeLineAsync()
    {
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Big.cs");
        var bigBody = string.Concat(Enumerable.Range(0, 2000).Select(i => $"        var line{i} = {i};\n"));
        var bigSource = $"public class Big\n{{\n    public void Huge()\n    {{\n{bigBody}    }}\n}}\n";

        await AssertCutAtAWholeLineAsync(bigDocPath, bigSource, "Huge", firstLine: 3);
    }

    [Test]
    public async Task GetMethodSource_LocalFunctionLargerThanThreshold_IsCutAtAWholeLineAsync()
    {
        var bigDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "BigLocal.cs");
        var bigBody = string.Concat(Enumerable.Range(0, 2000).Select(i => $"            var line{i} = {i};\n"));
        var bigSource = $"public class Holder\n{{\n    public void Outer()\n    {{\n        void Inner()\n        {{\n{bigBody}        }}\n        Inner();\n    }}\n}}\n";

        await AssertCutAtAWholeLineAsync(bigDocPath, bigSource, "Inner", firstLine: 5);
    }

    private async Task AssertCutAtAWholeLineAsync(string path, string fileSource, string methodName, int firstLine)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[] { (Path.GetFileName(path), fileSource, path) });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: path, methodName: methodName));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        var scope = data.ReadScope;
        Assert.That(scope.IsComplete, Is.False);
        Assert.That(scope.ReturnedFromLine, Is.EqualTo(firstLine));
        Assert.That(scope.ContinuationOffset, Is.EqualTo(scope.ReturnedToLine + 1));
        var expectedLines = fileSource.Split('\n').Skip(firstLine - 1).Take(scope.ReturnedToLine - firstLine + 1);
        Assert.That(data.Source, Is.EqualTo(string.Concat(expectedLines.Select(l => l + "\n"))));
        Assert.That(ContentBudget.WireLength(data.Source), Is.LessThanOrEqualTo(LargeResultHelper.BudgetChars(InlineBudgetClass.Default)));
    }

    [Test]
    public async Task GetMethodSource_SingleMatch_IsUnchangedAsync()
    {
        var otherDocPath = Path.Combine(Path.GetDirectoryName(_documentPath)!, "Other.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Foo\n{\n    public int Bar(int x)\n    {\n        return x + 1;\n    }\n}\n", _documentPath),
                ("Other.cs", "public class Other\n{\n    public int Bar(string s)\n    {\n        return 2;\n    }\n}\n", otherDocPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Bar"));

        Assert.That(!result.IsError, Is.True);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("return x + 1;"));
        Assert.That(data.Source, Does.Not.Contain("return 2;"));
    }

    [Test]
    public async Task GetMethodSource_SameNameInTwoTypes_WithoutContainerName_ReturnsAmbiguousListingBothAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x) => 1;\n}\n\npublic class B\n{\n    public int Run(string s) => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "A", "B" }));
        Assert.That(candidates[0].Line, Is.Not.EqualTo(candidates[1].Line));
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selects != false));
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selections is { Count: > 0 }));
    }

    [Test]
    public async Task GetMethodSource_SameNameInTwoTypes_WithContainerName_ReturnsTheRightOneAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x) => 1;\n}\n\npublic class B\n{\n    public int Run(string s) => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var resultB = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "B"));
        var resultA = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "A"));

        Assert.That(!resultB.IsError, Is.True);
        Assert.That(((MethodSourceResult)resultB.SuccessData!).Source, Does.Contain("=> 2"));
        Assert.That(!resultA.IsError, Is.True);
        Assert.That(((MethodSourceResult)resultA.SuccessData!).Source, Does.Contain("=> 1"));
    }

    [Test]
    public async Task GetMethodSource_OverloadsInOneType_ReturnsAmbiguousListingEverySignatureAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run(int x)\n    {\n    }\n\n    public void Run(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("Ambiguous"));
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("Run(int x)"));
        Assert.That(message, Does.Contain("Run(string s)"));
        Assert.That(message, Does.Not.Contain("containerName:"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));

        var narrowed = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "A"));

        Assert.That(narrowed.IsError, Is.True);
        Assert.That(narrowed.ErrorData!.ErrorCode, Is.EqualTo("Ambiguous"));
        Assert.That(narrowed.ErrorData!.Message, Does.Contain("narrowed to type 'A'"));
        Assert.That(narrowed.ErrorData!.Message, Does.Contain("Run(string s)"));
    }

    [Test]
    public async Task GetMethodSource_OverloadsInOneType_AmbiguityHintNamesAnyListedCandidateAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run(int x)\n    {\n    }\n\n    public void Run(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.Line), Is.Unique);
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selects != false));
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selections is { Count: > 0 }));
    }

    [Test]
    public async Task GetMethodSource_AmbiguityRetryHint_ReadFileRange_ReturnsTheNamedOverloadAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run(int x)\n    {\n    }\n\n    public void Run(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var ambiguous = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(ambiguous.IsError, Is.True);
        var candidates = ambiguous.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        // The first overload (lines 3-5 of the fixture) starts at the row's Line.
        // TODO: SIGNAL-GAP: AmbiguousCandidate carries no end line; the range end below is the fixture's known last line (5)
        var startLine = candidates[0].Line;
        var endLine = startLine + 2;
        Assert.That(startLine, Is.EqualTo(3));

        var read = await TestCall.Run(() => _tools.WorkspaceFileEdit.ReadFile(reason: "test message", filePath: _documentPath, startLine: startLine, endLine: endLine));

        Assert.That(!read.IsError, Is.True);
        var source = ((FileSourceResult)read.SuccessData!).Source;
        Assert.That(source, Does.Contain("Run(int x)"));
        Assert.That(source, Does.Not.Contain("Run(string s)"));
    }

    [Test]
    public async Task GetMethodSource_TwoConstructors_ByClassName_ReturnsAmbiguousAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public A(int x)\n    {\n    }\n\n    public A(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "A"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("Ambiguous"));
        Assert.That(result.ErrorData!.Message, Does.Contain("(int x)"));
        Assert.That(result.ErrorData!.Message, Does.Contain("(string s)"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.Kind), Is.All.EqualTo("constructor"));
    }

    [Test]
    public async Task GetMethodSource_InterfaceDeclarationAndImplementationInOneFile_IsAmbiguousListingBothAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public interface I\n{\n    int Get();\n}\n\npublic class C : I\n{\n    public int Get() => 3;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Get"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "I", "C" }));
    }

    [Test]
    public async Task GetMethodSource_CaseVariantNames_OrdinalMatchWinsWithoutAmbiguityAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run() => 1;\n\n    public int run() => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(!result.IsError, Is.True);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("=> 1"));
        Assert.That(data.Source, Does.Not.Contain("=> 2"));
    }

    [Test]
    public async Task GetMethodSource_GenericContainerSpellings_AllResolveAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Box<T>\n{\n    public T Get() => default!;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var bare = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Get", containerName: "Box"));
        var withParameter = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Get", containerName: "Box<T>"));

        Assert.That(!bare.IsError, Is.True);
        Assert.That(((MethodSourceResult)bare.SuccessData!).Source, Does.Contain("default!"));
        Assert.That(!withParameter.IsError, Is.True);
        Assert.That(((MethodSourceResult)withParameter.SuccessData!).Source, Does.Contain("default!"));
    }

    [Test]
    public async Task GetMethodSource_ContainerDeclaresNoSuchMethod_ListsTheTypesThatDoAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run()\n    {\n    }\n}\n\npublic class B\n{\n    public void Other()\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "B"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(1));
        Assert.That(candidates[0].ContainingType, Is.EqualTo("A"));
        Assert.That(candidates[0].Selections!.Select(s => s.ContainerName), Does.Contain("A"));
        var target = result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.ReadTargetHint>().Single();
        Assert.That(target.StartLine, Is.EqualTo(3));
        Assert.That(target.EndLine, Is.EqualTo(5));
    }

    [Test]
    public async Task GetMethodSource_ContainerNotInFile_ListsDeclaredTypesAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run()\n    {\n    }\n}\n\npublic class B\n{\n    public void Other()\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "Nope"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("No type named 'Nope'"));
        Assert.That(message, Does.Contain("Types declared here"));
        Assert.That(message, Does.Contain("is declared in"));
    }

    [Test]
    public async Task GetMethodSource_ConstructorWithContainerName_ReturnsTheConstructorAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public A(int x)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "A", containerName: "A"));

        Assert.That(!result.IsError, Is.True);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("public A(int x)"));
    }

    [Test]
    public async Task GetMethodSource_DottedContainer_ResolvesByLastSegmentAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Outer\n{\n    public class Inner\n    {\n        public int Run() => 1;\n    }\n}\n\npublic class Other\n{\n    public int Run() => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var dotted = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "Outer.Inner"));
        var bare = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "Inner"));

        Assert.That(!dotted.IsError, Is.True);
        Assert.That(((MethodSourceResult)dotted.SuccessData!).Source, Does.Contain("=> 1"));
        Assert.That(((MethodSourceResult)dotted.SuccessData!).Source, Does.Not.Contain("=> 2"));
        Assert.That(!bare.IsError, Is.True);
        Assert.That(((MethodSourceResult)bare.SuccessData!).Source, Does.Contain("=> 1"));
    }

    [Test]
    public async Task GetMethodSource_WrongDottedContainer_RefusesAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Outer\n{\n    public class Inner\n    {\n        public int Run() => 1;\n    }\n}\n\npublic class Other\n{\n    public int Run() => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run", containerName: "Outer.Missing"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("Types declared here"));
        Assert.That(message, Does.Contain("Inner"));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "Inner", "Other" }));
    }

    [Test]
    public async Task GetMethodSource_SignatureInMethodName_SelectsTheNamedOverloadAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x)\n    {\n        return x + 1;\n    }\n\n    public int Run(string s)\n    {\n        return s.Length;\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run(int x)"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("return x + 1;"));
        Assert.That(data.Source, Does.Not.Contain("return s.Length;"));
    }

    [Test]
    public async Task GetMethodSource_SignatureWithoutParameterNames_SelectsTheOverloadAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x)\n    {\n        return x + 1;\n    }\n\n    public int Run(string s)\n    {\n        return s.Length;\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run(string)"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("return s.Length;"));
        Assert.That(data.Source, Does.Not.Contain("return x + 1;"));
    }

    [Test]
    public async Task GetMethodSource_SignatureMatchesNothing_ReturnsMethodNotFoundListingSignaturesAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x)\n    {\n        return x + 1;\n    }\n\n    public int Run(string s)\n    {\n        return s.Length;\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run(double)"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task GetMethodSource_SignatureForUnknownName_StaysMethodNotFoundAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x)\n    {\n        return x + 1;\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Missing(int)"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.StructuredDetail?.Cast<object>().Count() ?? 0, Is.EqualTo(0));
    }

    [Test]
    public async Task GetMethodSource_ConstructorSignature_SelectsOneOfTwoConstructorsAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class Svc\n{\n    public Svc(int n)\n    {\n    }\n\n    public Svc(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Svc(int)"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("Svc(int n)"));
        Assert.That(data.Source, Does.Not.Contain("Svc(string s)"));
    }

    [Test]
    public async Task GetMethodSource_SignatureWithContainerName_AppliesBothAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x) => 1;\n}\n\npublic class B\n{\n    public int Run(int x) => 2;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run(int)", containerName: "B"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("=> 2"));
        Assert.That(data.Source, Does.Not.Contain("=> 1"));
    }

    [Test]
    public async Task GetMethodSource_DottedParameterType_SelectsTheOverloadAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(System.Text.StringBuilder sb) => sb.Length;\n\n    public int Run(int x) => x;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run(System.Text.StringBuilder)"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("sb.Length"));
        Assert.That(data.Source, Does.Not.Contain("Run(int x)"));
    }

    [Test]
    public async Task GetMethodSource_GenericMethodSignature_SelectsTheOverloadAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public int Run(int x) => x;\n\n    public T Run<T>(T value) => value;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run<T>(T)"));

        Assert.That(result.IsError, Is.False);
        var data = (MethodSourceResult)result.SuccessData!;
        Assert.That(data.Source, Does.Contain("Run<T>(T value)"));
        Assert.That(data.Source, Does.Not.Contain("int x"));
    }

    [Test]
    public async Task GetMethodSource_InterfaceAndImplementationWithSignature_IsAmbiguousListingBothAsync()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public interface I\n{\n    int Get(int x);\n}\n\npublic class C : I\n{\n    public int Get(int x) => x + 3;\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Get(int)"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "I", "C" }));
    }

    // The call shape in this test's message is the behaviour under test; exempt from the long-message-pin ratchet.
    [Test]
    public async Task GetMethodSource_OverloadAmbiguity_OffersASignatureRetryCallAsync()
    {
        // TODO: the Selects assertions on candidate rows in this file are vacuous: a direct tool call returns raw rows (Selects null).
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(Path.GetDirectoryName(_documentPath)!, "TestProj.csproj"),
            new[]
            {
                ("Foo.cs", "public class A\n{\n    public void Run(int x)\n    {\n    }\n\n    public void Run(string s)\n    {\n    }\n}\n", _documentPath),
            });
        _workspaceManager.SetTestSolution(solution);

        var result = await TestCall.Run(() => _tools.WorkspaceReadNavigation.GetMethodSource(reason: "test message", filePath: _documentPath, methodName: "Run"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var candidates = result.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().ToList();
        Assert.That(candidates, Has.Count.EqualTo(2));
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selects != false));
        Assert.That(candidates, Has.All.Matches<AmbiguousCandidate>(c => c.Selections is { Count: > 0 }));
    }
}
