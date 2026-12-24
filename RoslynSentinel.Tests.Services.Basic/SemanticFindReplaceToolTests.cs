using Microsoft.Extensions.Logging.Abstractions;

using System.IO;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.EditValidation;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tests for SemanticFindReplaceTools: rename a bool property/field and invert its polarity at every site.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("SemanticFindReplaceTools")] // sentinel:auto-category
public class SemanticFindReplaceToolTests
{

    [Test]
    [Description("Preview mode returns sites without writing")]
    public async Task SemanticFindReplace_PreviewMode_ReturnsSitesWithoutWriting()
    {
        var originalContent = @"public class C
{
    public bool IsSuccess { get; set; }
}

public class Usage
{
    private C _c = new();
    private void Test()
    {
        if (_c.IsSuccess)
        {
            var x = !_c.IsSuccess;
            _c.IsSuccess = false;
        }
    }
}";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, originalContent));
        var tools = BuildTools(workspace.Manager);

        var docCommentId = $"P:C.IsSuccess";

        // Call the tool in preview mode
        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing preview mode"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "HasError",
            mode: SemanticReplaceMode.preview));

        // Assert preview mode returns success with data
        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message);
        // SuccessData is an anonymous { mode, sites } object; sites are SemanticReplaceSite rows (PascalCase keys, Role as the enum's
        // number under a plain JsonSerializer). Preview carries no changeId: nothing was applied, so there is nothing to undo.
        var payload = System.Text.Json.JsonSerializer.SerializeToNode(result.SuccessData)!.AsObject();
        Assert.That(payload["mode"]!.GetValue<string>(), Is.EqualTo("preview"));
        Assert.That(payload.ContainsKey("changeId"), Is.False, "a preview applies nothing, so it has no changeId");

        // Source line numbers (1-based): the declaration is line 3, the usages lines 11, 13 and 14. The declaration row's role is
        // DeclarationInitializer (the observed classification of the property declaration), the rest are Read / NegatedRead / WriteLiteral.
        var sites = payload["sites"]!.AsArray();
        var rows = sites.Select(site => (
            Line: site!["Line"]!.GetValue<int>(),
            Role: site["Role"]!.GetValue<int>(),
            Before: site["Before"]!.GetValue<string>(),
            After: site["After"]!.GetValue<string>(),
            Unsupported: site["UnsupportedReason"])).ToList();
        Assert.That(rows, Has.Count.EqualTo(4), "declaration + 3 usages");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rows[0], Is.EqualTo((3, (int)SemanticReplaceRole.DeclarationInitializer, "IsSuccess { get; set; }", "HasError { get; set; } = true;", (System.Text.Json.Nodes.JsonNode?)null)));
            Assert.That(rows[1], Is.EqualTo((11, (int)SemanticReplaceRole.Read, "_c.IsSuccess", "!_c.HasError", (System.Text.Json.Nodes.JsonNode?)null)));
            Assert.That(rows[2], Is.EqualTo((13, (int)SemanticReplaceRole.NegatedRead, "!_c.IsSuccess", "_c.HasError", (System.Text.Json.Nodes.JsonNode?)null)));
            Assert.That(rows[3], Is.EqualTo((14, (int)SemanticReplaceRole.WriteLiteral, "_c.IsSuccess = false", "_c.HasError = true", (System.Text.Json.Nodes.JsonNode?)null)));
        }
        Assert.That(sites.Select(site => site!["FilePath"]!.GetValue<string>()).Distinct().Single(), Does.EndWith("SemanticFindReplaceFixture.cs"), "every site is in the one fixture file");

        // Verify file is unchanged
        var content = workspace.ReadText(FixtureRelativePath);
        Assert.That(content, Is.EqualTo(originalContent), "File should be unchanged after preview");
        Assert.That(content.Contains("IsSuccess"), "File should still contain original symbol name");
    }

    [Test]
    [Description("Apply mode rewrites file with renamed symbol and inverted logic")]
    public async Task SemanticFindReplace_ApplyMode_RewritesFileCorrectly()
    {
        // Kept on disk on purpose: the single end-to-end apply smoke for this tool (real write through
        // PersistentWorkspaceManager, then read back from disk). Other apply tests use InMemoryWorkspace.
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tools = BuildTools(workspaceManager);

        var targetFile = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories).First();
        var originalContent = @"public class C
{
    public bool IsSuccess { get; set; }
}

public class Usage
{
    private C _c = new();
    private void Test()
    {
        if (_c.IsSuccess)
        {
            _c.IsSuccess = false;
        }
    }
}";
        File.WriteAllText(targetFile, originalContent, System.Text.Encoding.UTF8);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var docCommentId = $"P:C.IsSuccess";

        // Call the tool in apply mode
        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing apply mode"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "HasError",
            mode: SemanticReplaceMode.apply));

        // Assert apply mode succeeds
        if (result.IsError)
        {
            Assert.Fail($"Apply mode failed with error: {result.ErrorData?.Message ?? "unknown error"}");
        }

        Assert.That(!result.IsError, Is.True);
        Assert.That(result.SuccessData, Is.Not.Null);

        // Verify file content changed on disk
        var diskContent = File.ReadAllText(targetFile);
        var expected = originalContent
            .Replace("public bool IsSuccess { get; set; }", "public bool HasError { get; set; } = true;")
            .Replace("if (_c.IsSuccess)", "if (!_c.HasError)")
            .Replace("_c.IsSuccess = false;", "_c.HasError = true;");
        Assert.That(diskContent, Is.EqualTo(expected));
    }

    [Test]
    [Description("Unknown symbol returns NotFound error")]
    public async Task SemanticFindReplace_UnknownSymbol_ReturnsNotFoundError()
    {
        var source = @"public class C
{
    public bool IsSuccess { get; set; }
}";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, source));
        var tools = BuildTools(workspace.Manager);

        var docCommentId = "P:C.UnknownMember";

        // Call with unknown symbol
        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing unknown symbol"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "HasError",
            mode: SemanticReplaceMode.preview));

        // Assert NotFound error
        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("Unsupported site returns TargetIneligible error with location info")]
    public async Task SemanticFindReplace_UnsupportedSite_ReturnsTargetIneligibleWithLocation()
    {
        var originalContent = @"public class C
{
    public bool IsSuccess { get; set; }
}

public class Usage
{
    private C _c = new();
    private void Test()
    {
        _c.IsSuccess |= true;
    }
}";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, originalContent));
        var tools = BuildTools(workspace.Manager);
        var targetFile = workspace.PathOf(FixtureRelativePath);

        var docCommentId = $"P:C.IsSuccess";

        // Call with unsupported site in preview mode
        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing unsupported site"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "HasError",
            mode: SemanticReplaceMode.preview));

        // Assert failure with proper error code
        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));

        // Verify error message contains the file name and line number (line 11 is the |= line)
        var message = result.ErrorData.Message;
        var fileName = Path.GetFileName(targetFile);
        Assert.That(message, Does.Contain(fileName), $"Error should mention the file name ({fileName})");
        Assert.That(message, Does.Contain(":11"), "Error should contain the line number (line 11 is the |= line)");

        // Verify file is unchanged
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent), "File should be unchanged after error");
    }

    [Test]
    [Description("Alias retarget: newName = the sibling of a computed inverse alias previews, then applies, leaving the alias declaration untouched")]
    public async Task SemanticFindReplace_AliasRetarget_PreviewThenApplyRewritesUsagesAndKeepsAliasDeclaration()
    {
        var originalContent = @"public class C
{
    private bool _isError;
    public bool IsError { get => _isError; set => _isError = value; }
    public bool IsSuccess { get => !_isError; set => _isError = !value; }
}

public class Usage
{
    private C _c = new();
    private void Test()
    {
        if (_c.IsSuccess)
        {
            var x = !_c.IsSuccess;
            _c.IsSuccess = false;
        }
    }
}";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, originalContent));
        var tools = BuildTools(workspace.Manager);

        var docCommentId = "P:C.IsSuccess";

        // Renaming in place stays refused, and the message teaches the alias-retarget form.
        var refused = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing alias in-place refusal"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "HasSucceeded",
            mode: SemanticReplaceMode.preview));
        Assert.That(!refused.IsError, Is.False);
        Assert.That(refused.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(refused.ErrorData.Message, Does.Contain("alias retarget"));
        Assert.That(refused.ErrorData.Message, Does.Contain("'IsError'"));

        var preview = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing alias retarget preview"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "IsError",
            mode: SemanticReplaceMode.preview));
        Assert.That(!preview.IsError, Is.True, preview.ErrorData?.Message);
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent), "File should be unchanged after preview");

        var apply = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing alias retarget apply"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: docCommentId,
            newName: "IsError",
            mode: SemanticReplaceMode.apply));
        Assert.That(!apply.IsError, Is.True, apply.ErrorData?.Message);

        var expected = originalContent
            .Replace("if (_c.IsSuccess)", "if (!_c.IsError)")
            .Replace("var x = !_c.IsSuccess;", "var x = _c.IsError;")
            .Replace("_c.IsSuccess = false;", "_c.IsError = true;");
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(expected));
    }

    [Test]
    [Description("A struct without a constructor cannot take the initializer: apply still compiles and the result carries the typed gap")]
    public async Task SemanticFindReplace_StructWithoutConstructor_AppliesAndReportsDefaultValueGap()
    {
        var originalContent = @"public struct S
{
    public bool IsSuccess;
}";
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, originalContent));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing default value gap"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: "F:S.IsSuccess",
            newName: "HasError",
            mode: SemanticReplaceMode.apply));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var site = System.Text.Json.JsonSerializer.SerializeToNode(result.SuccessData)!["sites"]!.AsArray().Single()!;
        Assert.That(site["DefaultValueGap"]!.GetValue<string>(), Is.EqualTo(nameof(DefaultValueGap.StructWithoutConstructor)));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(originalContent.Replace("IsSuccess", "HasError")));
    }

    // The local named HasError shadows the renamed property, so the rewritten "!HasError" applies to an int and the compile gate rejects.
    private const string ShadowedNewNameSource = @"public class C
{
    public bool IsSuccess { get; set; }

    private void Test()
    {
        var HasError = 1;
        if (IsSuccess)
        {
        }

        _ = HasError;
    }
}";

    [Test]
    [Description("A compile-breaking apply carries the compiler-error lookup and the edit-impact detail although the service passes neither delegate")]
    public async Task SemanticFindReplace_CompileBreakingApply_CarriesLookupTextAndImpactDetail()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, ShadowedNewNameSource));
        var tools = new SemanticFindReplaceService(new SemanticReplaceEngine(workspace.Manager),
            Support.Basic.TestEngines.ValidationEngine(workspace.Manager),
            workspace.Manager,
            NullLogger<SemanticFindReplaceService>.Instance,
            Support.Basic.TestEngines.ValidateAndApplyService(workspace.Manager));

        var result = await TestCall.Run(() => tools.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing a compile-breaking apply"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: "P:C.IsSuccess",
            newName: "HasError",
            mode: SemanticReplaceMode.apply));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(result.ErrorData.StructuredDetail, Has.Count.EqualTo(1));
        Assert.That(result.ErrorData.StructuredDetail![0], Is.TypeOf<EditImpactDetail>(), "without the describer the items are the bare diagnostics");
        Assert.That(() => System.Text.Json.JsonDocument.Parse(result.ErrorData.Detail!), Throws.InstanceOf<System.Text.Json.JsonException>(), "without the describer the detail is the diagnostics as JSON");
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(ShadowedNewNameSource));
    }

    [Test]
    [Description("A caller's own lookup delegate wins over the service's describer")]
    public async Task ValidateAndApply_CallerSuppliedDelegate_WinsOverDescriber()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, ShadowedNewNameSource));
        var changes = new Dictionary<FilePathWrapper, string>
        {
            [workspace.PathOf(FixtureRelativePath)] = ShadowedNewNameSource.Replace("if (IsSuccess)", "if (Missing)"),
        };
        const string CallerText = "caller supplied";

        var refusal = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Support.Basic.TestEngines.ValidateAndApplyService(workspace.Manager).ValidateAndApplyAsync(
            Support.Basic.TestEngines.ValidationEngine(workspace.Manager),
            workspace.Manager,
            NullLogger<SemanticFindReplaceService>.Instance,
            changes,
            "Test",
            describeValidationFailure: (_, _) => Task.FromResult(ValidationFailureText.TextOnly(CallerText))));

        Assert.That(refusal.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(refusal.Detail, Is.EqualTo(CallerText));
        Assert.That(refusal.StructuredDetail![0], Is.TypeOf<EditImpactDetail>(), "the delegate left null is still defaulted");
    }

    private const string FixtureRelativePath = "ContosoOrders.Core/SemanticFindReplaceFixture.cs";

    private static SemanticFindReplaceService BuildTools(IWorkspaceManager workspaceManager) =>
    new(new SemanticReplaceEngine(workspaceManager),
        Support.Basic.TestEngines.ValidationEngine(workspaceManager),
        workspaceManager,
        NullLogger<SemanticFindReplaceService>.Instance,
        new ValidateAndApplyService(null));
}
