using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not-found text of the MemberRefactoringEngine method, type and namespace lookups that moved onto MemberRefactoringNotFound
// (plan_not_found_error_orientation, Step 5c sweep slice B1). Each producer is driven through the tool that reaches it: a near-miss
// name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets the no-similar-name fact, and a refused edit writes nothing. Facts and options only: no policy wording, no bare "not found.".
// Engine-direct (the lookup miss is asserted at the engine):
//  - AddRemoveParamsAsync (tool route: MethodSignature/ParameterEdit addParams/removeParams).
//  - ConvertMethodToPropertyAsync (tool route: ApplyMethodCodeTransform, in Tools.Experimental).
// MakeMethodStatic and SortMembers are reached only through CodeTransformTools (Tools.Experimental), which this project cannot
// reference; their tool-level tests are in RoslynSentinel.Tests.Server/CodeTransformMissMethodTypeTests.cs.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberRefactoringMissMethodTypeTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator : IPriced
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;

            public int ApplyDiscount(int rate) => rate;
        }

        public interface IPriced
        {
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // The near name of a file-wide lookup is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    private static void AssertRetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate)
    {
        var retry = facts?.OfType<RetryTargetHint>().SingleOrDefault(hint => hint.CorrectedValue == candidate);
        Assert.That(retry, Is.Not.Null, $"A RetryTargetHint offers '{candidate}'.");
        Assert.That(retry!.FailedValue, Is.EqualTo(wanted));
        Assert.That(retry.Selection.Name, Is.EqualTo(candidate));
        AssertFactsAndOptionsOnly(message);
    }

    private static void AssertNoCandidate(string message, IReadOnlyList<IEngineHint> facts, string filePath)
    {
        DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    private static RefactoringSignatureTools SignatureTools(InMemoryWorkspace workspace) =>
        new(Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager));

    private static SignatureEditEngine CreateSignatureEngine(InMemoryWorkspace workspace) =>
        Support.Basic.TestEngines.SignatureEditEngine(workspace.Manager);

    private static MemberEditEngine CreateMemberEditEngine(InMemoryWorkspace workspace) =>
        Support.Basic.TestEngines.MemberEditEngine(workspace.Manager);

    // ---- MethodSignature view: GetMethodParametersAsync ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureView_MisspeltMethod_OffersTheNearMethodAndKeepsTheSearchedFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.view, "ComputeTotl"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertRetryTarget(message, result.ErrorData?.Facts, "ComputeTotl", "ComputeTotal");
        Assert.That(message, Does.Contain("Searched: method declarations matching this name"));
        var search = result.Facts.OfType<NameSearchHint>().Single();
        Assert.That(search, Is.EqualTo(new NameSearchHint(SearchMode.text, "ComputeTotl")), "The name can still be searched as text.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureView_NoSimilarMethod_StatesTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.view, AlienName));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertNoCandidate(message, result.Facts, workspace.PathOf(FileName));
        Assert.That(message, Does.Contain("Searched: method declarations matching this name"));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureAdd_ExistingParameterName_CarriesTheDeclarationReadFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.add, "ComputeTotal", paramName: "rate", paramType: "int"));
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var read = result.Facts.OfType<ReadTargetHint>().Single();
        Assert.That((read.StartLine, read.EndLine), Is.EqualTo(((int?)5, (int?)5)));
    }

    // ---- MethodSignature add / remove: AddMethodParameterAsync, RemoveMethodParameterAsync ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureAdd_MisspeltMethod_OffersTheNearMethodAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.add, "ComputeTotl", paramName: "extra", paramType: "int"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "ComputeTotl", "ComputeTotal");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureAdd_NoSimilarMethod_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.add, AlienName, paramName: "extra", paramType: "int"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureRemove_MisspeltMethod_OffersTheNearMethodAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.remove, "ComputeTotl", paramName: "tax"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "ComputeTotl", "ComputeTotal");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureRemove_NoSimilarMethod_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignatureTool(reason: "test message", workspace.PathOf(FileName), MethodParameterAction.remove, AlienName, paramName: "tax"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- ModifyBaseType: AddBaseTypeAsync, RemoveBaseTypeAsync ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeAdd_MisspeltType_OffersTheNearTypeAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf(FileName), "OrderPricingCalculater", "IDisposable", AddRemoveAction.add));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeAdd_NoSimilarType_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf(FileName), AlienName, "IDisposable", AddRemoveAction.add));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeRemove_MisspeltType_OffersTheNearTypeAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf(FileName), "OrderPricingCalculater", "IPriced", AddRemoveAction.remove));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyBaseTypeRemove_NoSimilarType_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseTypeTool(reason: "test message", workspace.PathOf(FileName), AlienName, "IPriced", AddRemoveAction.remove));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- Member addTopLevelType: AddTopLevelTypeAsync namespace lookup ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task MemberAddTopLevelType_MisspeltNamespace_OffersTheNearNamespaceAndListsTheFilesNamespaces()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.addTopLevelType, namespaceName: "Billing.Ordrs", newMemberSource: "public class Gadget { }"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertRetryTarget(message, result.ErrorData?.Facts, "Billing.Ordrs", "Billing.Orders");
        Assert.That(message, Does.Contain("Namespaces declared in"));
        Assert.That(message, Does.Not.Contain("Available:"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task MemberAddTopLevelType_NoSimilarNamespace_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =Support.Basic.TestTools.RefactoringStructuralTools(workspace.Manager);
        var result = await TestCall.Run(() => tools.MemberTool(reason: "test message", workspace.PathOf(FileName), MemberAction.addTopLevelType, namespaceName: AlienName, newMemberSource: "public class Gadget { }"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertNoCandidate(message, result.Facts, workspace.PathOf(FileName));
        Assert.That(message, Does.Contain("Namespaces declared in"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- Engine-direct: AddRemoveParamsAsync method lookup ----

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task AddRemoveParams_MisspeltMethod_ThrowsNotFoundWithTheNearMethod()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateSignatureEngine(workspace).AddRemoveParamsAsync(workspace.PathOf(FileName), "ComputeTotl"));
        AssertRetryTarget(ex!.Message, ex.Facts, "ComputeTotl", "ComputeTotal");
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("ComputeTotl"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task AddRemoveParams_NoSimilarMethod_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateSignatureEngine(workspace).AddRemoveParamsAsync(workspace.PathOf(FileName), AlienName));
        AssertNoCandidate(ex!.Message, ex.Facts, workspace.PathOf(FileName));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
    }

    // ---- Engine-direct: ConvertMethodToPropertyAsync method lookup ----

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertMethodToProperty_MisspeltMethod_ThrowsNotFoundWithTheNearMethod()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMemberEditEngine(workspace).ConvertMethodToPropertyAsync(workspace.PathOf(FileName), "ApplyDiscont"));
        AssertRetryTarget(ex!.Message, ex.Facts, "ApplyDiscont", "ApplyDiscount");
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("ApplyDiscont"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertMethodToProperty_NoSimilarMethod_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMemberEditEngine(workspace).ConvertMethodToPropertyAsync(workspace.PathOf(FileName), AlienName));
        AssertNoCandidate(ex!.Message, ex.Facts, workspace.PathOf(FileName));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
    }
}
