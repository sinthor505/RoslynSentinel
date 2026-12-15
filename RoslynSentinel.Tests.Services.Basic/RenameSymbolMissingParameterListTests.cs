using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common;
using RoslynSentinel.Common.LineEndings;

using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Services.Basic;

// Eval run 20261109-233953-684 T8/T10: the model called RenameSymbol with docCommentId "M:Ns.Type.CalcDisc" (no parameter list),
// got "no longer resolves", and concluded its rejected edit had changed the file. RenameSymbol now resolves a method id that
// lacks its parameter list by containing type plus name: one method of that name is used (and the response says so), several
// overloads are refused with every full id listed. Runs on a real PersistentWorkspaceManager; dryRun keeps the files untouched.
[TestFixture]
[Category("RefactoringSignatureTools")]
public class RenameSymbolMissingParameterListTests
{
    private const string ProjectName = "RenameMissingParams";

    private const string Source = "namespace T;\r\n"
        + "public class Calc\r\n{\r\n"
        + "    public decimal CalcDisc(decimal amount, decimal rate) => amount * rate;\r\n"
        + "}\r\n"
        + "public class Overloaded\r\n{\r\n"
        + "    public int Get(int a) => a;\r\n"
        + "    public int Get(string s) => s.Length;\r\n"
        + "}\r\n";

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RenameMissingParams", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static FakeWorkspaceManager NewManager(string file)
    {
        var project = new AdhocWorkspace().AddProject(ProjectName, LanguageNames.CSharp);
        // A framework reference keeps the candidate compile free of environment errors, as in StaleReadEngineToolsTests.
        var solution = project.WithMetadataReferences([MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]).Solution;
        solution = solution.GetProject(project.Id)!
            .AddDocument(Path.GetFileName(file), SourceText.From(Source), filePath: file).Project.Solution;
        var manager = FakeWorkspaceManager.ReadWrite();
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(solution);
        return manager;
    }

    private static async Task<SentinelCallToolResult<object>> RenameAsync(string docCommentId, string newName)
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "Calc.cs");
            File.WriteAllText(file, Source);
            using var manager = NewManager(file);
            var service = TestTools.RefactoringSignatureService(manager);
            return await TestCall.Run(() => service.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: docCommentId, newName: newName, dryRun: true));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RenameSymbol_MethodIdWithoutParameterList_UniqueMethod_ResolvesAndNotesTheFullIdAsync()
    {
        var result = await RenameAsync("M:T.Calc.CalcDisc", "CalculateDiscountedTotal");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var json = JsonSerializer.Serialize(result.SuccessData);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(json, Does.Contain("CalculateDiscountedTotal"));
            Assert.That(json, Does.Contain("docCommentIdNote"));
            Assert.That(json, Does.Contain("M:T.Calc.CalcDisc(System.Decimal,System.Decimal)"), "the note names the full id");
        }
    }

    [Test]
    public async Task RenameSymbol_MethodIdWithoutParameterList_TwoOverloads_ErrorsAndListsBothFullIdsAsync()
    {
        var result = await RenameAsync("M:T.Overloaded.Get", "Fetch");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.InvalidArgument), result.ErrorData.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.Message, Does.Contain("missing its parameter list"));
            Assert.That(result.ErrorData.Message, Does.Contain("M:T.Overloaded.Get(System.Int32)"));
            Assert.That(result.ErrorData.Message, Does.Contain("M:T.Overloaded.Get(System.String)"));
        }
    }

    [Test]
    public async Task RenameSymbol_MethodIdWithoutParameterList_NoSuchMethod_StaysNotFoundWithTheNoSimilarNameTextAsync()
    {
        var result = await RenameAsync("M:T.Calc.Nope", "Whatever");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound), result.ErrorData.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.Message, Does.Contain("Nope"), "the wanted name is echoed");
            Assert.That(result.ErrorData.Message, Does.Contain("No symbol in the solution has a similar name"));
            Assert.That(result.ErrorData.Message, Does.Contain("the symbol does not exist in this solution."), "the fact that a symbol missing from the orientation result does not exist is stated");
            Assert.That(result.ErrorData.Message, Does.Not.Contain("tell the user"));
            Assert.That(result.ErrorData.Message, Does.Not.Contain("no longer resolves"));
        }
    }

    [Test]
    public async Task RenameSymbol_MethodIdWithoutParameterList_WrongGenericArity_IsNotFoundAsync()
    {
        // Calc.CalcDisc is not generic, so an id naming it with arity 2 does not name it.
        var result = await RenameAsync("M:T.Calc.CalcDisc``2", "Whatever");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound), result.ErrorData.Message);
    }

    [Test]
    public async Task RenameSymbol_ChangeIdPassedAsDocCommentId_SaysItIsNotAnIdInsteadOfRenamedAsync()
    {
        // Batch H4 R4 T6.1: the changeId from an undo hint was passed as the symbol id.
        var result = await RenameAsync("0cbca485", "Whatever");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound), result.ErrorData.Message);
        Assert.That(result.ErrorData.Message, Does.Contain("is not a documentation-comment ID"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("no longer resolves"));
    }

    [Test]
    public async Task RenameSymbol_SnippetRouteCancelled_PropagatesOperationCanceledNotAnErrorResultAsync()
    {
        // Commit cba864e6a: ResolveRenameTargetBySnippetAsync rethrows cancellation instead of folding it into an error result.
        // A cancelled error result would surface as ResultErrorException, which CatchAsync<OperationCanceledException> does not catch.
        // The token is NOT pre-cancelled: WriteTargetResolver reads the solution first and would throw before the snippet route's
        // try is entered. Instead the fake throws OperationCanceledException from the snippet route's own solution read.
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "Calc.cs");
            File.WriteAllText(file, Source);
            using var manager = NewManager(file);
            var service = TestTools.RefactoringSignatureService(manager);
            var thrownInSnippetRoute = false;
            manager.OnSolutionRead = () =>
            {
                if (Environment.StackTrace.Contains(SnippetRouteMethodName, StringComparison.Ordinal))
                {
                    thrownInSnippetRoute = true;
                    throw new OperationCanceledException();
                }
            };

            var caught = await Assert.CatchAsync<OperationCanceledException>(async () => await RenameBySnippetAsync(service, file));

            Assert.That(caught, Is.Not.Null);
            Assert.That(thrownInSnippetRoute, Is.True, "the cancellation must originate inside the snippet route, not earlier");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private const string SnippetRouteMethodName = "ResolveRenameTargetBySnippetAsync";

    private static Task<object> RenameBySnippetAsync(RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService service, string file)
        => service.RenameSymbol(
            reason: "test message",
            projectName: ProjectName,
            docCommentId: null,
            newName: "CalculateDiscountedTotal",
            dryRun: true,
            filePath: file,
            contextSnippet: "public decimal CalcDisc(decimal amount, decimal rate)",
            symbolName: "CalcDisc");

    [Test]
    public async Task RenameSymbol_SnippetRoute_WithoutHook_SucceedsAsDryRunAsync()
    {
        // Guards the setup of the cancellation test below: the same call must reach and pass the snippet route.
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "Calc.cs");
            File.WriteAllText(file, Source);
            using var manager = NewManager(file);
            var service = TestTools.RefactoringSignatureService(manager);

            var result = await TestCall.Run(() => RenameBySnippetAsync(service, file));

            Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
            Assert.That(JsonSerializer.Serialize(result.SuccessData), Does.Contain("CalculateDiscountedTotal"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RenameSymbol_RenameProducesNoFileChanges_IsTargetIneligibleAsync()
    {
        // Commit cba864e6a: a rename whose PendingChanges is empty is refused as TargetIneligible (it was a plain Exception).
        // Metadata symbols have no source declaration to rewrite, so the renamer yields no changes for them.
        var result = await RenameAsync("T:System.String", "Text");

        Assert.That(result.IsError, Is.True, "a rename that writes nothing must not succeed");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible), result.ErrorData.Message);
    }
}
