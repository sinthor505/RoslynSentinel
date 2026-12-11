using RoslynSentinel.Common;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ChangeSignatureDescriptionAndRefusalTests
{
    private static readonly string CrlfSimpleSource = Sources.Order.ReplaceLineEndings("\r\n");

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_ReversesConstructorParameters()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Order.cs"), "Order", new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0) });
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("Order(string customerName, int orderId)"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_KeepAsDeprecatedWrapper_DryRun_ReportsWrapperAndLeavesFileUnchanged()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", "public class Calc\r\n{\r\n    public int Add(int a, string b) => a + b.Length;\r\n}"));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var before = workspace.ReadText("Calc.cs");
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0) }, dryRun: true, oldSignature: ChangeSignatureOldSignature.keepAsDeprecatedWrapper);
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData?.Description, Does.Contain("wrapper"));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_AutoOldSignature_MethodGroupCaller_DryRunAndApplyAgree()
    {
        const string saverSource = "public class Saver { public int Save(int id, string name) => id; }";
        const string callerSource = "public class Caller\r\n{\r\n    public void Run(Saver s) { System.Func<int, string, int> f = s.Save; }\r\n}";
        var parameters = new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0) };

        using var dryWorkspace = InMemoryWorkspace.Create(("Saver.cs", saverSource), ("Caller.cs", callerSource));
        var dryTools =Support.Basic.TestTools.CoreRefactoringTools(dryWorkspace.Manager);
        var dryResult = await dryTools.ChangeSignatureTool(reason: "test message", dryWorkspace.PathOf("Saver.cs"), "Save", parameters, dryRun: true);

        Assert.That(dryResult.IsError, Is.False, $"error: {dryResult.ErrorData?.Message}");
        Assert.That(dryResult.SuccessData?.Description, Does.Contain("as an [Obsolete] wrapper"));
        Assert.That(string.Join("\n", ((AppliedChangeSummary)dryResult.SuccessData!).OtherData!.Select(f => f.Message)), Does.Contain("Left on deprecated wrapper").And.Contain("Caller.cs:3"));
        Assert.That(dryWorkspace.ReadText("Saver.cs"), Is.EqualTo(saverSource));
        Assert.That(dryWorkspace.ReadText("Caller.cs"), Is.EqualTo(callerSource));

        using var applyWorkspace = InMemoryWorkspace.Create(("Saver.cs", saverSource), ("Caller.cs", callerSource));
        var applyTools =Support.Basic.TestTools.CoreRefactoringTools(applyWorkspace.Manager);
        var applyResult = await applyTools.ChangeSignatureTool(reason: "test message", applyWorkspace.PathOf("Saver.cs"), "Save", parameters, dryRun: false);

        Assert.That(applyResult.IsError, Is.False, $"error: {applyResult.ErrorData?.Message}");
        Assert.That(applyResult.SuccessData?.Description, Is.EqualTo(dryResult.SuccessData?.Description));
        Assert.That(string.Join("\n", ((AppliedChangeSummary)applyResult.SuccessData!).OtherData!.Select(f => f.Message)), Does.Contain("Left on deprecated wrapper").And.Contain("Caller.cs:3"));
        Assert.That(applyWorkspace.ReadText("Saver.cs"), Is.Not.EqualTo(saverSource));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task Items_Merge()
    {
        // One successful write whose payload holds both the write chokepoint item (ApplyOtherData stands in for it)
        // and the tool's own item (the auto oldSignature wrapper note for the method-group caller).
        const string saverSource = "public class Saver { public int Save(int id, string name) => id; }";
        const string callerSource = "public class Caller\r\n{\r\n    public void Run(Saver s) { System.Func<int, string, int> f = s.Save; }\r\n}";
        using var workspace = InMemoryWorkspace.Create(("Saver.cs", saverSource), ("Caller.cs", callerSource));
        workspace.Manager.ApplyOtherData = [new OtherDataItem("WriteChokepoint", "chokepoint item")];
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var parameters = new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0) };
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Saver.cs"), "Save", parameters, dryRun: false);

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var sources = ((AppliedChangeSummary)result.SuccessData!).OtherData!.Select(item => item.Source).ToList();
        Assert.That(sources, Does.Contain("WriteChokepoint"));
        Assert.That(sources, Does.Contain("ChangeSignature"));
    }

    // The ChangeSignature summary says what the change did (adds / removes / reorders), not always "Reorders".
    private static async Task<string?> ChangeSignatureDescriptionAsync(string fileName, string source, string methodName, params ChangeSignatureParameterInput[] parameters)
    {
        using var workspace = InMemoryWorkspace.Create((fileName, source));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf(fileName), methodName, parameters);
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        return result.SuccessData?.Description;
    }

    private const string TwoParameterCalc = "public class Calc\r\n{\r\n    public int Add(int a, int b) => a;\r\n}";

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_AddedParameter_SaysAdds()
    {
        var description = await ChangeSignatureDescriptionAsync("Calc.cs", TwoParameterCalc, "Add", new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0"));
        Assert.That(description, Does.StartWith("Adds parameters of 'Add' in Calc.cs."));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_RemovedTrailingParameter_SaysRemoves()
    {
        var description = await ChangeSignatureDescriptionAsync("Calc.cs", TwoParameterCalc, "Add", new ChangeSignatureParameterInput(OriginalIndex: 0));
        Assert.That(description, Does.StartWith("Removes parameters of 'Add' in Calc.cs."));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_ReorderedParameters_SaysReorders()
    {
        var description = await ChangeSignatureDescriptionAsync("Calc.cs", TwoParameterCalc, "Add", new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0));
        Assert.That(description, Does.StartWith("Reorders parameters of 'Add' in Calc.cs."));
        Assert.That(description, Does.Not.Contain("Adds").And.Not.Contain("Removes"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_AddAndReorder_NamesBoth()
    {
        var description = await ChangeSignatureDescriptionAsync("Calc.cs", TwoParameterCalc, "Add", new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0"), new ChangeSignatureParameterInput(OriginalIndex: 0));
        Assert.That(description, Does.StartWith("Adds and reorders parameters of 'Add' in Calc.cs."));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_AddAndRemove_NamesBoth()
    {
        var description = await ChangeSignatureDescriptionAsync("Calc.cs", TwoParameterCalc, "Add", new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0"));
        Assert.That(description, Does.StartWith("Adds and removes parameters of 'Add' in Calc.cs."));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_Description_Constructor_NamesTheConstructor()
    {
        var description = await ChangeSignatureDescriptionAsync("Order.cs", CrlfSimpleSource, "Order", new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0));
        Assert.That(description, Does.StartWith("Reorders parameters of the 'Order' constructor in Order.cs."));
    }

    // Deliberate refusals throw TargetIneligible from the engine before anything is planned, so dry run and apply refuse alike and nothing is written.
    [TestCase(true)]
    [TestCase(false)]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_RemovedParameterStillUsed_IsTargetIneligibleAndWritesNothing(bool dryRun)
    {
        const string source = "public class Calc\r\n{\r\n    public int Add(int a, int b) => a + b;\r\n}";
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", source));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0) }, dryRun: dryRun);
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("Cannot remove parameter 'b' (originalIndex 1)"));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_EmptyParameterList_IsTargetIneligibleAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", Array.Empty<ChangeSignatureParameterInput>());
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("Edit the declaration and its call sites directly."));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    // An entry that keeps an existing parameter by originalIndex cannot also retype or rename it: the request is refused with the existing parameter named, not silently dropped.
    [TestCase(true)]
    [TestCase(false)]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_OriginalIndexWithDifferentType_IsRefusedNamingTheExistingParameterAndWritesNothing(bool dryRun)
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Type: "string"), new ChangeSignatureParameterInput(OriginalIndex: 1) }, dryRun: dryRun);
        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, ToolErrorCode.InvalidArgument, "asks for type string");
        Assert.That(result.ErrorData?.Message, Does.Contain("is int a").And.Contain("ReplaceSnippet batchEdits"));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_OriginalIndexWithDifferentName_IsRefusedAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "first") });
        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, ToolErrorCode.InvalidArgument, "asks for name first");
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    // The rename refusal's ready call is built from the shape's declaration snippet, so the snippet is checked here instead of the message text.
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_OriginalIndexWithNewName_IsRefusedAndShapeSnippetResolvesTheParameter()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "first"), new ChangeSignatureParameterInput(OriginalIndex: 1) });
        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, ToolErrorCode.InvalidArgument);
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));

        var engine = new SignatureEditEngine(workspace.Manager);
        var shape = await engine.GetChangeSignatureTargetShapeAsync(new FilePathWrapper(workspace.PathOf("Calc.cs"), workspace.Manager.GetSolutionRoot()), "Add", includeParameterSnippets: true);
        var snippet = shape!.ParameterSnippets[0]!;
        var solution = workspace.Manager.CurrentSolution!;
        var document = solution.GetDocument(solution.GetDocumentIdsWithFilePath(workspace.PathOf("Calc.cs")).Single())!;
        var symbol = await SnippetSymbolLocator.FindNamedSymbolInSnippetAsync(document, snippet.ContextSnippet, "a", snippet.LineBefore, null, CancellationToken.None);
        Assert.That(symbol, Is.InstanceOf<IParameterSymbol>());
        Assert.That(symbol!.Name, Is.EqualTo("a"));
        Assert.That(symbol.ContainingSymbol.Name, Is.EqualTo("Add"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_OriginalIndexWithMatchingTypeAndName_StillReorders()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 1, Type: "i n t", Name: "b"), new ChangeSignatureParameterInput(OriginalIndex: 0, Type: "int", Name: "a") });
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Calc.cs"), Does.Contain("Add(int b, int a)"));
    }

    // An identity list (every parameter kept in its current position, nothing added or removed) would change nothing: refused, not reported as a success.
    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_IdentityParameterList_IsRefusedAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(OriginalIndex: 1, Type: "int", Name: "b") });
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.Message, Does.Contain("equals the current one").And.Contain("nothing would change"));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_ParameterlessMethod_IsTargetIneligibleAndWritesNothing()
    {
        const string source = "public class Calc\r\n{\r\n    public void Reset() { }\r\n}";
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", source));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Reset", new[] { new ChangeSignatureParameterInput(Name: "x", Type: "int", DefaultValue: "0") });
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("declares no parameters"));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_InterfaceMember_IsTargetIneligibleAndWritesNothing()
    {
        const string source = "public interface ICalc\r\n{\r\n    int Add(int a, int b);\r\n}\r\npublic class Calc : ICalc\r\n{\r\n    public int Add(int a, int b) => a + b;\r\n}";
        using var workspace = InMemoryWorkspace.Create(("ICalc.cs", source));
        var tools =Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("ICalc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0") });
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(workspace.ReadText("ICalc.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_SignatureOnInterfacePair_StillRefusedAsTargetIneligible()
    {
        // Step 8: narrowing the interface member by signature must not bypass the D31 interface-pair refusal.
        const string source = "public interface ICalc\r\n{\r\n    int Add(int a, int b);\r\n}\r\npublic class Calc : ICalc\r\n{\r\n    public int Add(int a, int b) => a + b;\r\n}";
        using var workspace = InMemoryWorkspace.Create(("ICalc.cs", source));
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("ICalc.cs"), "Add(int, int)", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0") });
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(workspace.ReadText("ICalc.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ChangeSignature_PairImplementationFirst_IsTargetIneligibleAndWritesNothing()
    {
        const string source = "public class Calc : ICalc\r\n{\r\n    public int Add(int a, int b) => a + b;\r\n}\r\npublic interface ICalc\r\n{\r\n    int Add(int a, int b);\r\n}";
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", source));
        var tools = Support.Basic.TestTools.CoreRefactoringTools(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", workspace.PathOf("Calc.cs"), "Add", new[] { new ChangeSignatureParameterInput(OriginalIndex: 0), new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(Name: "c", Type: "int", DefaultValue: "0") });
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(source));
    }
}
