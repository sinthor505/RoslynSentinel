using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("AdvancedRefactoringTools")] // sentinel:auto-category
public class MassiveRefactoringTests
{
    private IWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _basicRefactoringEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private RefactoringStructuralTools _refactoringStructuralTools;
    private RefactoringSignatureTools _refactoringSignatureTools;
    private AdvancedRefactoringTools _advancedRefactoringTools;
    private StructuralRefactoringEngine _structuralRefactoringEngine;
    private string _tempDir;

    [SetUp]
    public void Setup()
    {
        // unique temp dir; a bare path wrote into the working directory (leak)
        _tempDir = Path.Combine(Path.GetTempPath(), "MassiveRefactoring_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        var config = Support.Basic.TestEngines.SentinelConfiguration();
        _workspaceManager = FakeWorkspaceManager.ReadWrite();

        var sr = Support.Basic.TestEngines.StructuralRefinementEngine(_workspaceManager, config);
        var mapping = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MappingEngine(_workspaceManager);
        var semLib = Support.Advanced.TestEnginesAdvanced.SemanticRefactoringEngine(_workspaceManager);
        var advLogic = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        var style = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CodeStyleEngine(_workspaceManager, config);
        var codeFlow = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        var advRefactoring = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AdvancedRefactoringEngine(_workspaceManager);
        var logicOpt = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        var modernization = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, config);
        var nav = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _basicRefactoringEngine = Support.Basic.TestEngines.BasicRefactoringEngine(_workspaceManager, NullLogger<BasicRefactoringEngine>.Instance, config);
        _advancedRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AdvancedRefactoringEngine(_workspaceManager);
        _structuralRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);

        _refactoringStructuralTools =Support.Basic.TestTools.RefactoringStructuralTools(Support.Basic.TestTools.RefactoringStructuralService(
            _basicRefactoringEngine,
            Support.Basic.TestEngines.MemberEditEngine(_workspaceManager, config),
            Support.Basic.TestEngines.AttributeEditEngine(_workspaceManager),
            Support.Basic.TestEngines.StaticConversionEngine(_workspaceManager),
            sr,
            Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance),
            _workspaceManager,
            Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance),
            NullLogger<RefactoringStructuralService>.Instance));
        _refactoringSignatureTools = new RefactoringSignatureTools(new RefactoringSignatureService(
            _basicRefactoringEngine,
            Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager, config),
            _workspaceManager,
            Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance),
            Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance),
            NullLogger<RefactoringSignatureService>.Instance,
            new ValidateAndApplyService(null)));

        // ExtractMembersTool / MoveTypeTool moved to AdvancedRefactoringTools in the server split.
        _advancedRefactoringTools = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.AdvancedRefactoringTools(_workspaceManager);
    }

    [TearDown]
    // unique temp dir; a bare path wrote into the working directory (leak)
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup; a locked file must not fail the fixture teardown.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup; a locked file must not fail the fixture teardown.
        }
    }

    // unique temp dir; a bare path wrote into the working directory (leak)
    private string PathOf(string fileName) => Path.Combine(_tempDir, fileName);

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    // ── Bug 62: ExtractMembersToPartial -> Missing Namespace + Usings ─────────
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task BUG_62_ExtractMembersToPartial_IncludesNamespaceAndUsings()
    {
        const string code = @"using System;
using System.Collections.Generic;

namespace MyApp.Services
{
    public partial class DataService
    {
        public void Method1() { }
        public void Method2() { }
    }
}";
        SetSource(code, "DataService.cs");
        var result = await _structuralRefactoringEngine.ExtractMembersToPartialAsync("DataService.cs", "DataService", new[] { "Method1" });
        Assert.That(result, Is.Not.Null, "Should return a result");
        Assert.That(result, Is.Not.Empty, "Should contain extracted file");
        // Get the extracted partial file content
        var partialFileContent = result.Values.First();
        // The result should contain namespace declaration
        Assert.That(partialFileContent, Does.Contain("namespace MyApp.Services"), "Extracted partial file must include the namespace");
        // Should also include usings
        Assert.That(partialFileContent, Does.Contain("using System;"), "Extracted partial file must include usings");
        // Should contain the extracted method
        Assert.That(partialFileContent, Does.Contain("Method1"), "Extracted partial file must contain the extracted method");
    }


    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    [Category("SymbolLocation")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task RenameSymbol_ShouldUpdateReferences(int id)
    {
        var source = $"public class C{id} {{ public void OldM{id}() {{}} public void U() {{ OldM{id}(); }} }}";
        // unique temp dir; a bare path wrote into the working directory (leak)
        var path = PathOf($"C{id}.cs");
        File.WriteAllText(path, source);
        SetSource(source, path);

        // RenameSymbolTool takes a SymbolHandle (projectName, docCommentId) -> resolve it
        // via SymbolNavigationEngine first, as an agent would via LocateSymbolTool.
        var symbolNavEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var handle = (await symbolNavEngine.LocateSymbolAsync($"OldM{id}")).Single();

        var result = await Support.Basic.TestCall.Run(() => _refactoringSignatureTools.RenameSymbolTool(
            reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!,
            newName: $"NewM{id}"));
        Assert.That(!result.IsError, Is.True);
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.That(json, Contains.Substring($"NewM{id}"));
    }

    // H2 R3: a model edited a call site that a RenameSymbol had just rewritten (stale oldContent). The success result quotes the rewritten
    // lines the way the rename lift summary does and says not to edit them again.
    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task RenameSymbol_Success_QuotesTheRewrittenCallSitesAndSaysNotToEditThemAgain()
    {
        var source = "public class Cq\r\n{\r\n    public void OldQ() { }\r\n    public void U() { OldQ(); }\r\n    public void V() { OldQ(); }\r\n}\r\n";
        var path = PathOf("Cq.cs");
        File.WriteAllText(path, source);
        SetSource(source, path);
        var symbolNavEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var handle = (await symbolNavEngine.LocateSymbolAsync("OldQ")).Single();

        var result = await Support.Basic.TestCall.Run(() => _refactoringSignatureTools.RenameSymbolTool(
            reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!, newName: "NewQ"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData?.GetType().GetProperty("callSitesNote"), Is.Null, "the text callSitesNote is replaced by the typed callSites");
        var callSites = result.SuccessData?.GetType().GetProperty("CallSites")?.GetValue(result.SuccessData) as IReadOnlyList<RewrittenFileSites>;
        Assert.That(callSites, Is.Not.Null, "RenameSymbol's success data must carry callSites");
        var file = callSites!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(file.File, Does.EndWith("Cq.cs"));
            Assert.That(file.Lines.Any(l => l.Line == 4 && l.Text.Contains("public void U() { NewQ(); }")), Is.True, "line 4 carries its new text");
            Assert.That(file.Lines.Any(l => l.Line == 5 && l.Text.Contains("public void V() { NewQ(); }")), Is.True, "line 5 carries its new text");
            Assert.That(file.MoreCount, Is.EqualTo(0));
        }
        Assert.That(result.Hints, Is.Not.Null, "a real rename that rewrote call sites carries the DoNotRepeat hint");
        Assert.That(result.Hints!, Has.Count.EqualTo(1));
        Assert.That(result.Hints![0], Is.EqualTo(new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)));
    }

    // H3: RenameSymbol remembers the lines it rewrote, so a later ReplaceSnippet with the old text of one of them can be told what happened.
    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task RenameSymbol_Success_RemembersTheRewrittenLinesForALaterStaleEdit()
    {
        var source = "public class Cr\r\n{\r\n    public void OldR() { }\r\n    public void U() { OldR(); }\r\n}\r\n";
        var path = PathOf("Cr.cs");
        File.WriteAllText(path, source);
        SetSource(source, path);
        var symbolNavEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        var handle = (await symbolNavEngine.LocateSymbolAsync("OldR")).Single();

        var result = await Support.Basic.TestCall.Run(() => _refactoringSignatureTools.RenameSymbolTool(
            reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!, newName: "NewR"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var note = RewrittenLineMemory.Shared.Explain(path, "public void U() { OldR(); }", (await _workspaceManager.ReadCommittedTextAsync(path))!);
        Assert.That(note, Is.EqualTo("Cr.cs:4 was rewritten by RenameSymbol earlier: it now reads 'public void U() { NewR(); }'. Re-read the file or use the new text."));
    }
}
