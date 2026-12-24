using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Snippets;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("WorkspaceTools")]
public class ReplaceSnippetNoTypeLeftGuardTests
{
    private const string PricingRelativePath = "ContosoOrders.Core/OrderPricingCalculator.cs";
    private const string InterfaceRelativePath = "ContosoOrders.Core/IOrderPricingCalculator.cs";
    private const string TwoTypesRelativePath = "ContosoOrders.Core/Pair.cs";
    private const string EmptyRelativePath = "ContosoOrders.Core/Empty.cs";

    private const string PricingSource = """
    namespace ContosoOrders.Core;

    public class OrderPricingCalculator
    {
        public decimal CalcDisc(decimal a) => a;
    }
    """;

    private const string InterfaceSource = """
    namespace ContosoOrders.Core;

    public interface IOrderPricingCalculator
    {
        decimal CalcDisc(decimal a);
    }
    """;

    private const string TwoTypesSource = """
    namespace ContosoOrders.Core;

    public class First { public int A() => 1; }
    public class Second { public int B() => 2; }
    """;

    private static InMemoryWorkspace CreateWorkspace() =>
        InMemoryWorkspace.Create((PricingRelativePath, PricingSource), (InterfaceRelativePath, InterfaceSource), (TwoTypesRelativePath, TwoTypesSource));

    [Test]
    public async Task ReplaceSnippet_WholeFileToEmpty_IsRefusedAndFileUnchanged()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalInterface = workspace.ReadText(InterfaceRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "clear the whole interface file by replacing its entire content with nothing",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(InterfaceRelativePath),
            oldContent: InterfaceSource,
            newContent: ""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an edit that leaves a type-less file must be refused");
            Assert.That(result.ErrorData?.Message, Does.Contain("no type declaration"));
            Assert.That(result.ErrorData?.Facts.OfType<NoTypeLeftHint>().Single().TypeNames, Is.EqualTo(new[] { "IOrderPricingCalculator" }), "the fact names the types the Member remove calls are built from");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
            Assert.That(result.ErrorData?.Message, Does.Contain("IOrderPricingCalculator.cs"));
            Assert.That(result.ErrorData?.Message, Does.Contain("declares IOrderPricingCalculator"), "the refusal lists the declared type even when there is one");
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("<TypeName>"));
            Assert.That(result.ErrorData?.Message, Does.Not.Contain(workspace.PathOf(InterfaceRelativePath)), "the refusal names the workspace-relative path, not an absolute one");
        }
        Assert.That(workspace.ReadText(InterfaceRelativePath), Is.EqualTo(originalInterface), "a refused edit must not write the file");
    }

    [Test]
    public async Task ReplaceSnippet_WholeTwoTypeFileToEmpty_ListsEveryTypeAndOffersMemberRemovePerType()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalTwoTypes = workspace.ReadText(TwoTypesRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "clear the whole two-type file by replacing its entire content with nothing",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(TwoTypesRelativePath),
            oldContent: TwoTypesSource,
            newContent: ""));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an edit that leaves a type-less file must be refused");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
            Assert.That(result.ErrorData?.Message, Does.Contain("declares First, Second"));
            Assert.That(result.ErrorData?.Facts.OfType<NoTypeLeftHint>().Single().TypeNames, Is.EqualTo(new[] { "First", "Second" }), "each declared type gets its own Member remove call");
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("<TypeName>"));
        }
        Assert.That(workspace.ReadText(TwoTypesRelativePath), Is.EqualTo(originalTwoTypes), "a refused edit must not write the file");
    }

    [Test]
    public async Task ReplaceSnippet_RemovingOneOfTwoTypes_IsApplied()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "remove the second class and keep the first",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(TwoTypesRelativePath),
            oldContent: "public class Second { public int B() => 2; }",
            newContent: ""));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(TwoTypesRelativePath), Does.Contain("public class First"));
            Assert.That(workspace.ReadText(TwoTypesRelativePath), Does.Not.Contain("class Second"));
        }
    }

    [Test]
    public async Task ReplaceSnippetBatch_OneItemEmptiesAFile_NothingWritten()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var originalPricing = workspace.ReadText(PricingRelativePath);
        var originalInterface = workspace.ReadText(InterfaceRelativePath);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "annotate the calculator and clear the interface file in one batch",
            action: ProposedChangeAction.apply,
            batchEdits:
            [
                new SnippetEdit { FilePath = workspace.PathOf(PricingRelativePath), OldContent = "public class OrderPricingCalculator", NewContent = "public class OrderPricingCalculator // reviewed" },
                new SnippetEdit { FilePath = workspace.PathOf(InterfaceRelativePath), OldContent = InterfaceSource, NewContent = "" },
            ]));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "a batch that empties a file must be refused as a whole");
            Assert.That(result.ErrorData?.Message, Does.Contain("ReplaceSnippet batch: "));
            Assert.That(result.ErrorData?.Message, Does.Contain("no type declaration"));
        }
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(originalPricing), "nothing in a refused batch may be written");
            Assert.That(workspace.ReadText(InterfaceRelativePath), Is.EqualTo(originalInterface), "nothing in a refused batch may be written");
        }
    }

    [Test]
    public async Task ReplaceSnippet_OnEmptyFile_SaysEmptyAndNamesRecoveryTools()
    {
        using var workspace = InMemoryWorkspace.Create((EmptyRelativePath, ""), (InterfaceRelativePath, InterfaceSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "insert a class into a file that was emptied earlier",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(EmptyRelativePath),
            oldContent: "",
            newContent: "public class Restored { }"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an empty file has no text for oldContent to match");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData?.Message, Does.Contain("is empty"));
            Assert.That(result.ErrorData?.Facts.OfType<EmptyFileHint>().Count(), Is.EqualTo(1));
            Assert.That(result.ErrorData?.Message, Does.Contain("Empty.cs"));
        }
        Assert.That(workspace.ReadText(EmptyRelativePath), Is.EqualTo(""));
    }

    [Test]
    public async Task CreateFile_ExistingEmptyFile_WritesContentAndSaysSo()
    {
        var directory = Directory.CreateTempSubdirectory("ReplaceSnippetNoTypeLeft_").FullName;
        try
        {
            var emptyPath = Path.Combine(directory, "EmptyHolder.cs");
            await File.WriteAllTextAsync(emptyPath, "");
            using var workspaceManager = CreateFakeOver(directory);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);
            var content = "public class EmptyHolder { }";

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.CreateFile(reason: "restore the emptied file with new content", filePath: emptyPath, content: content));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
                Assert.That(((ApplyChangesResult)result.SuccessData!).OtherData?.Count(item => item.Source == OtherDataItem.Sources.CreateFile), Is.EqualTo(1));
            }
            Assert.That(await workspaceManager.ReadCommittedTextAsync(emptyPath), Is.EqualTo(content));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Removes every line of IOrderPricingCalculator's declaration; the namespace line stays.
    private const string RemoveInterfaceDiff = "@@ -3,4 +3,0 @@\n-public interface IOrderPricingCalculator\n-{\n-    decimal CalcDisc(decimal a);\n-}\n";

    private const string RemoveNamespaceDiff = "@@ -1,1 +1,0 @@\n-namespace ContosoOrders.Core;\n";

    private const string NamespaceLine = "namespace ContosoOrders.Core;";

    private static WholeFileWriteService DiffTools(InMemoryWorkspace workspace) =>
    RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(workspace.Manager);

    // The warning naming the moved types is the behaviour under test and Finding has no typed field for them;
    // the category sits on this helper because the message check is here.
    [Category("MessageTextSubject")]
    // TODO: SIGNAL-GAP: RoslynSentinel.Services.Basic/FileEdits/TypeDeclarationEditGuard.cs:16 the NamespaceRemoved item has no typed field for the moved type names; suggest a typed MovedTypes list on the item
    private static void AssertNamespaceWarning(IEnumerable<OtherDataItem> findings, params string[] typeNames)
    {
        var warnings = findings.Where(finding => finding.Source == "NamespaceRemoved").ToList();
        Assert.That(warnings, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warnings[0].Severity, Is.EqualTo(FindingSeverity.Warning));
            foreach (var typeName in typeNames)
                Assert.That(warnings[0].Message, Does.Contain(typeName));
        }
    }

    [Test]
    public async Task ApplyUnifiedDiff_LeavesNoType_IsRefusedAndFileUnchanged([Values] ProposedChangeAction action)
    {
        using var workspace = CreateWorkspace();
        var original = workspace.ReadText(InterfaceRelativePath);

        var result = await TestCall.Run(() => DiffTools(workspace).ApplyUnifiedDiffTool(
            reason: "remove the only type through a unified diff",
            action: action,
            filePath: workspace.PathOf(InterfaceRelativePath),
            unifiedDiff: RemoveInterfaceDiff));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
            Assert.That(workspace.ReadText(InterfaceRelativePath), Is.EqualTo(original));
        }
    }

    [Test]
    public async Task ApplyDiff_DiffFormatLeavesNoType_IsRefusedAndFileUnchanged([Values] ProposedChangeAction action)
    {
        using var workspace = CreateWorkspace();
        var original = workspace.ReadText(InterfaceRelativePath);

        var result = await TestCall.Run(() => DiffTools(workspace).ApplyDiffTool(
            reason: "remove the only type through ApplyDiff",
            changesetFormat: ChangesetFormat.diff,
            action: action,
            filePath: workspace.PathOf(InterfaceRelativePath),
            unifiedDiff: RemoveInterfaceDiff));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
            Assert.That(workspace.ReadText(InterfaceRelativePath), Is.EqualTo(original));
        }
    }

    [Test]
    public async Task ApplyUnifiedDiff_RemovesOnlyNamespaceLine_AppliesWithWarning()
    {
        using var workspace = CreateWorkspace();

        var result = await TestCall.Run(() => DiffTools(workspace).ApplyUnifiedDiffTool(
            reason: "remove the namespace line through a unified diff",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(InterfaceRelativePath),
            unifiedDiff: RemoveNamespaceDiff));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        AssertNamespaceWarning(((ApplyChangesResult)result.SuccessData!).OtherData ?? [], "IOrderPricingCalculator");
        Assert.That(workspace.ReadText(InterfaceRelativePath), Does.Not.Contain(NamespaceLine));
    }

    [Test]
    public async Task ReplaceSnippet_RemovesOnlyNamespaceLine_SucceedsWithWarningNamingMovedTypes([Values] ProposedChangeAction action)
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "remove the namespace line from the two-type file",
            action: action,
            filePath: workspace.PathOf(TwoTypesRelativePath),
            oldContent: NamespaceLine,
            newContent: ""));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var payload = (ReplaceSnippetResult)result.SuccessData!;
        var items = action == ProposedChangeAction.apply ? payload.ReplacementResult!.OtherData : payload.OtherData;
        AssertNamespaceWarning(items ?? [], "First", "Second");
    }

    [Test]
    public async Task ReplaceSnippetBatch_RemovesOnlyNamespaceLine_SucceedsWithWarning()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "remove the namespace line in a batch",
            action: ProposedChangeAction.apply,
            batchEdits: [new SnippetEdit { FilePath = workspace.PathOf(TwoTypesRelativePath), OldContent = NamespaceLine, NewContent = "" }]));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        AssertNamespaceWarning(((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!.OtherData ?? [], "First", "Second");
    }

    [Test]
    public async Task ReplaceRange_RemovesOnlyNamespaceLine_SucceedsWithWarning()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceRange(
            reason: "delete the namespace line as a range",
            filePath: workspace.PathOf(TwoTypesRelativePath),
            firstLineText: NamespaceLine,
            lastLineText: NamespaceLine,
            newContent: ""));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        AssertNamespaceWarning(((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!.OtherData ?? [], "First", "Second");
    }

    [Test]
    public async Task ReplaceSnippet_NamespaceKept_HasNoNamespaceWarning()
    {
        using var workspace = CreateWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.WorkspaceFileEdit.ReplaceSnippet(
            reason: "remove the second class and keep the namespace",
            action: ProposedChangeAction.apply,
            filePath: workspace.PathOf(TwoTypesRelativePath),
            oldContent: "public class Second { public int B() => 2; }",
            newContent: ""));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var nested = ((ReplaceSnippetResult)result.SuccessData!).ReplacementResult!;
        Assert.That(nested.SucceededFiles, Has.Count.EqualTo(1));
        Assert.That((nested.OtherData ?? []).Select(finding => finding.Source), Does.Not.Contain("NamespaceRemoved"));
    }

    // A fake with one empty project rooted at the directory; the files under test stay real files on disk.
    private static FakeWorkspaceManager CreateFakeOver(string directory)
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SolutionPath = Path.Combine(directory, "Test.sln");
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(directory, "TestProj.csproj"), []));
        return workspaceManager;
    }

    [Test]
    public async Task CreateFile_ExistingNonEmptyFile_StillRefused()
    {
        var directory = Directory.CreateTempSubdirectory("ReplaceSnippetNoTypeLeft_").FullName;
        try
        {
            var existingPath = Path.Combine(directory, "Populated.cs");
            var originalContent = "public class Populated { }";
            await File.WriteAllTextAsync(existingPath, originalContent);
            using var workspaceManager = CreateFakeOver(directory);
            var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspaceManager);

            var result = await TestCall.Run(() => tools.WorkspaceFileEdit.CreateFile(reason: "try to overwrite a populated file with CreateFile", filePath: existingPath, content: "public class Replacement { }"));

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.IsError, Is.True);
                Assert.That(result.ErrorData?.Message, Does.Contain("already exists"));
                Assert.That(workspaceManager.WorkspaceVersion, Is.Zero, "a refused CreateFile must not apply anything");
                Assert.That(await workspaceManager.ReadCommittedTextAsync(existingPath), Is.Null, "a refused CreateFile must not add the document");
            }
            Assert.That(await File.ReadAllTextAsync(existingPath), Is.EqualTo(originalContent));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
