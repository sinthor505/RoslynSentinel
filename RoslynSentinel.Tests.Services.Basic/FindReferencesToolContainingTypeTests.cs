// Tool-layer coverage for FindReferences containingType: two same-named methods in two types, with a
// caller of First.Run. containingType picks the named type's member without a filePath; without it the
// by-name lookup stays ambiguous.

using System.IO;
using System.Text.Json;

using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("WorkspaceTools")]
public class FindReferencesToolContainingTypeTests
{
    private const string TestSdkCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.10.1\" />\n  </ItemGroup>\n</Project>\n";

    // The Run() lines are identical in both types, so only containingType (or filePath plus snippet) can pick one.
    private const string Source =
        "public class First\n{\n    public void Run() { }\n}\n\npublic class Second\n{\n    public void Run() { }\n}\n\npublic class Consumer\n{\n    public void Use(First f) { f.Run(); }\n}\n";

    private string _dir = string.Empty;
    private string _docPath = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "FindReferencesContainingType_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "CtProj"));
        var csprojPath = Path.Combine(_dir, "CtProj", "CtProj.csproj");
        File.WriteAllText(csprojPath, TestSdkCsproj);
        _docPath = Path.Combine(_dir, "CtProj", "Types.cs");

        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "CtProj",
            csprojPath,
            [("Types.cs", Source, _docPath)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    [Test]
    public async Task FindReferences_ContainingType_ResolvesTheNamedTypesMember()
    {
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService>(_workspaceManager);

        // The fixture is a test project; without filePath its hits are hidden by default unless includeTests is set.
        var result = await TestCall.Run(() => tools.FindReferences(
            reason: "containerName step 8: by-name Run narrowed to First without filePath",
            symbolName: "Run",
            kind: FindReferencesKind.all,
            containingType: "First",
            includeTests: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        var json = JsonSerializer.Serialize(result);
        Assert.That(json, Does.Contain("Use"), "The caller of First.Run (Consumer.Use) must be returned.");
    }

    [Test]
    public async Task FindReferences_ContainingTypeWithFilePath_ResolvesTheNamedTypesMember()
    {
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService>(_workspaceManager);

        var result = await TestCall.Run(() => tools.FindReferences(
            reason: "containerName step 8: by-name Run narrowed to First with filePath pinned",
            symbolName: "Run",
            kind: FindReferencesKind.all,
            filePath: _docPath,
            containingType: "First", includeTests: false));

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode + ": " + result.ErrorData?.Message);
        var json = JsonSerializer.Serialize(result);
        Assert.That(json, Does.Contain("Use"), "The caller of First.Run (Consumer.Use) must be returned.");
    }

    [Test]
    public async Task FindReferences_NoContainingType_StillAmbiguous()
    {
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Navigation.SymbolRelationshipService>(_workspaceManager);

        var result = await TestCall.Run(() => tools.FindReferences(
            reason: "containerName step 8 control: by-name Run without containerName stays ambiguous",
            symbolName: "Run",
            kind: FindReferencesKind.all, includeTests: false));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }
}
