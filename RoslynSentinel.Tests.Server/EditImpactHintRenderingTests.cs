using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// The compile-gate rejection of an edit that renames a method while a caller in another file still uses the old name.
/// Each case calls the real ReplaceSnippet tool on an in-memory solution (real compile gate, no disk writes), so the
/// rejection carries the edit-impact fact, then renders it through CallToolFailureHandler, the route a thrown
/// refusal takes. Asserts error codes, hint tool names and argument values, never wording.
/// </summary>
[TestFixture]
public class EditImpactHintRenderingTests
{
    private const string RenameTool = "RenameSymbol";
    private const string ReplaceSnippetName = "ReplaceSnippet";
    private const string OldMethodSignature = "CalcDisc(decimal a)";
    private const string NewMethodSignature = "CalculateDiscountedTotal(decimal a)";
    private const string NewMethodName = "CalculateDiscountedTotal";
    private const string PricingRelativePath = "ContosoOrders.Core/OrderPricingCalculator.cs";
    private const string CheckoutRelativePath = "ContosoOrders.Core/OrderCheckout.cs";

    private const string PricingSource = """
    namespace ContosoOrders.Core;

    public class OrderPricingCalculator
    {
        public decimal CalcDisc(decimal a) => a;
    }
    """;

    private const string CheckoutSource = """
    namespace ContosoOrders.Core;

    class OrderCheckout
    {
        decimal F(OrderPricingCalculator c) => c.CalcDisc(1m);
    }
    """;

    private const string TwoMethodPricingSource = """
    namespace ContosoOrders.Core;

    public class OrderPricingCalculator
    {
        public decimal CalcDisc(decimal a) => a;
        public decimal CalcTax(decimal a, decimal rate) => a * rate;
    }
    """;

    private const string TwoMethodCheckoutSource = """
    namespace ContosoOrders.Core;

    class OrderCheckout
    {
        decimal F(OrderPricingCalculator c) => c.CalcDisc(1m) + c.CalcTax(1m, 2m);
    }
    """;

    private const string TwoMethodOldContent = "public decimal CalcDisc(decimal a) => a;\n    public decimal CalcTax(decimal a, decimal rate) => a * rate;";

    private const string TwoMethodNewContent = "public decimal CalculateDiscountedTotal(decimal a) => a;\n    public decimal ComputeTax(decimal a, decimal rate) => a * rate;";

    private InMemoryWorkspace _workspace = null!;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _workspace = InMemoryWorkspace.Create((PricingRelativePath, PricingSource), (CheckoutRelativePath, CheckoutSource));
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _workspace.Dispose();
    }

    [Test]
    public async Task RenameBreaksCaller_AllToolsCallable_RendersRenameSymbolWithNewName()
    {
        using var wire = await RejectRenameAsync(surface: null);

        AssertRejectedAsValidationFailure(wire);
        var message = wire.RootElement.GetProperty("errorData").GetProperty("message").GetString()!;
        Assert.That(NextStepText.Extract(message), Is.Null);
        Assert.That(SingleCall(wire, RenameTool).GetProperty("newName").GetString(), Is.EqualTo(NewMethodName));
    }

    [Test]
    public async Task RenameBreaksCaller_RenameSymbolNotCallable_RendersNoRenameSymbolHint()
    {
        var surface = new ActiveToolSurface(
            "test",
            new HashSet<string>(),
            new HashSet<string>(),
            new HashSet<string>(),
            new HashSet<string> { "WorkspaceTools" },
            allowedToolNames: new HashSet<string> { ReplaceSnippetName });

        using var wire = await RejectRenameAsync(surface);

        AssertRejectedAsValidationFailure(wire);
        var message = wire.RootElement.GetProperty("errorData").GetProperty("message").GetString()!;
        Assert.That(NextStepText.Extract(message), Is.Null);
        Assert.That(CallsTo(wire, RenameTool), Is.Empty);
        // The replace-snippet batch caveat stays callable, so hints is non-empty and this case cannot pass on an empty result.
        Assert.That(wire.RootElement.GetProperty("hints").GetArrayLength(), Is.GreaterThan(0));
    }

    // Two renames in one edit: each rename gets exactly one copyable RenameSymbol call, nothing more.
    [Test]
    public async Task TwoMethodsRenamedInOneEdit_AllToolsCallable_RendersOneRenameSymbolCallPerRename()
    {
        using var _ = LiftRenamesOptions.OverrideForCurrentContext(false);
        using var workspace = InMemoryWorkspace.Create((PricingRelativePath, TwoMethodPricingSource), (CheckoutRelativePath, TwoMethodCheckoutSource));

        using var wire = await RejectRenameAsync(surface: null, workspace, TwoMethodOldContent, TwoMethodNewContent);

        AssertRejectedAsValidationFailure(wire);
        var calls = CallsTo(wire, RenameTool);
        Assert.That(calls, Has.Count.EqualTo(2), "hints: " + wire.RootElement);
        Assert.That(calls.Select(call => call.GetProperty("arguments").GetProperty("newName").GetString()),
            Is.EquivalentTo(new[] { "CalculateDiscountedTotal", "ComputeTax" }));
    }

    // Renames the declarations only, so the compile gate rejects the edit: a caller in the other file no longer binds.
    private async Task<JsonDocument> RejectRenameAsync(ActiveToolSurface? surface, InMemoryWorkspace? workspace = null, string oldContent = OldMethodSignature, string newContent = NewMethodSignature)
    {
        workspace ??= _workspace;
        using var rendering = BuildRendering(surface);
        var pricingBefore = workspace.ReadText(PricingRelativePath);
        var tools = TestTools.WorkspaceTools(workspace.Manager);

        JsonDocument? wire = null;
        try
        {
            await tools.ReplaceSnippetTool(
                "rename on the declaration only",
                ProposedChangeAction.apply,
                workspace.PathOf(PricingRelativePath),
                oldContent,
                newContent);
        }
        catch (Exception ex)
        {
            var failure = CallToolFailureHandler.ToFailureResult(ex, ReplaceSnippetName, rendering);
            wire = JsonDocument.Parse(failure.Content.OfType<TextContentBlock>().Single().Text);
        }

        Assert.That(wire, Is.Not.Null, "the rejected edit must throw");
        Assert.That(workspace.ReadText(PricingRelativePath), Is.EqualTo(pricingBefore), "a rejected edit must not write the declaring file");
        return wire!;
    }

    // ToFailureResult reads the tool surface from the services, so a restricted surface is registered here.
    private static ServiceProvider BuildRendering(ActiveToolSurface? surface)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRendering();
        services.AddSingleton<ISolutionCandidateSource>(new NoCandidates());
        if (surface is not null)
        {
            services.AddSingleton(surface);
        }

        return services.BuildServiceProvider();
    }

    private static List<JsonElement> CallsTo(JsonDocument wire, string toolName)
    {
        if (!wire.RootElement.TryGetProperty("hints", out var hints))
        {
            return [];
        }

        return hints.EnumerateArray()
            .Where(hint => hint.TryGetProperty("tool", out var tool) && tool.GetString() == toolName)
            .ToList();
    }

    private static JsonElement SingleCall(JsonDocument wire, string toolName)
    {
        var calls = CallsTo(wire, toolName);
        Assert.That(calls, Has.Count.EqualTo(1), "hints: " + wire.RootElement);
        return calls[0].GetProperty("arguments");
    }

    private static void AssertRejectedAsValidationFailure(JsonDocument wire)
    {
        Assert.That(wire.RootElement.GetProperty("isError").GetBoolean(), Is.True, wire.RootElement.ToString());
        Assert.That(wire.RootElement.GetProperty("errorData").GetProperty("errorCode").GetString(),
            Is.EqualTo(FailureCode.ValidationFailed), wire.RootElement.ToString());
    }

    private sealed class NoCandidates : ISolutionCandidateSource
    {
        public SolutionCandidates GetSolutionCandidates() => new(null, []);
    }
}
