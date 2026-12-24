using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveMember not-found guidance (Decision 2 standard): a ranked "Did you mean" with one prefilled retry, or the
// does-not-exist fact when no member name is similar. In-memory (InMemoryWorkspace).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberNotFoundTests
{
    private const string Original = "public class Src\r\n{\r\n    public static int CalcDisc(int x) { return x; }\r\n    public static int OrderCheckout(int x) { return x; }\r\n    public static int GetTotal(int x) { return x; }\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NotFound_NearMissName_SuggestsNearestNameWithRetry()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Original));
        var before = workspace.ReadText("Refactor.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["CalcDsc"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("Did you mean 'CalcDisc'"), "The nearest member name is suggested.");
        var retry = result.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set["memberNames"], Is.EqualTo("[\"CalcDisc\"]"), "The prefilled retry carries the nearest name.");
        Assert.That(message, Does.Contain("CalcDsc"), "The requested name is echoed.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A refused move must not write the file.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NotFound_NoSimilarName_SaysItDoesNotExist()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Original));
        var before = workspace.ReadText("Refactor.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["ApplyLoyaltyBonus"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("has a similar name"), "The no-candidate sentence is present.");
        Assert.That(message, Does.Contain("does not exist in 'Src'"), "The does-not-exist fact is present.");
        Assert.That(message, Does.Not.Contain("tell the user"), "No policy wording.");
        Assert.That(message, Does.Not.Contain("Did you mean"), "No suggestion is made without a similar name.");
        Assert.That(message, Does.Not.Contain("You MUST"), "No mandatory wording.");
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf("Refactor.cs"));
        Assert.That(result.Facts.OfType<RetryInputsHint>(), Is.Empty);
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A refused move must not write the file.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NotFound_PartialMatch_KeepsNothingMovedAndStatesItDoesNotExist()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Original));
        var before = workspace.ReadText("Refactor.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["CalcDisc", "ApplyLoyaltyBonus"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("were not found"), "The partial-match branch is taken.");
        Assert.That(message, Does.Contain("Nothing was moved"), "The partial-match branch still says nothing was moved.");
        Assert.That(message, Does.Contain("does not exist in 'Src'"), "The does-not-exist fact is present.");
        Assert.That(message, Does.Not.Contain("tell the user"), "No policy wording.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A refused move must not write the file.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NotFound_OneNearMissAndOneUnknown_CarriesOutlineFactAndNoRetry()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", Original));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["CalcDsc", "ApplyLoyaltyBonus"], targetClassName: "Target"));
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf("Refactor.cs"));
        Assert.That(result.Facts.OfType<RetryInputsHint>(), Is.Empty, "A retry that keeps the unknown name would be refused again.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NotFound_NearMissOfOverloadedName_OffersOneRetryPerSignature()
    {
        const string overloaded = "public class Src\r\n{\r\n    public static int CalcDisc(int x) { return x; }\r\n    public static int CalcDisc(int x, int y) { return x; }\r\n}\r\n\r\npublic class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", overloaded));
        var before = workspace.ReadText("Refactor.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: ["CalcDsc"], targetClassName: "Target"));
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));

        var hints = result.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(hints, Has.Count.EqualTo(2), "One retry per signature of the overloaded name.");
        var offered = hints.Select(h => System.Text.Json.JsonSerializer.Deserialize<string[]>(h.Set["memberNames"])!).ToList();
        Assert.That(offered, Is.EqualTo(new[] { new[] { "CalcDisc(int)" }, new[] { "CalcDisc(int, int)" } }));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A refused move must not write the file.");

        // The hinted value must be accepted: repeat the call with it.
        var retry = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Src", memberNames: offered[0], targetClassName: "Target"));
        Assert.That(retry.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.NotFound));
        Assert.That(retry.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.Ambiguous));
    }
}
