using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the MemberRefactoringEngine method, type and namespace lookups that moved onto MemberRefactoringNotFound
// (plan_not_found_error_orientation, Step 5c sweep slice B1). Each producer is driven through the tool that reaches it: a near-miss
// name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets the no-similar-name fact, and a refused edit writes nothing. Facts and options only: no policy wording, no bare "not found.".
// Engine-direct (the lookup miss is asserted at the engine):
//  - AddRemoveParamsAsync (tool route: MethodSignature/ParameterEdit addParams/removeParams).
// ConvertMethodToPropertyAsync is in Tests.Engines.Advanced/MemberTransformMissMethodTests.cs.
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

    private static void AssertFactsAndOptionsOnly(string message) =>
    RoslynSentinel.Tests.Support.NotFoundMessageAssert.FactsAndOptionsOnly(message);

    // The near name of a file-wide lookup is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    private static void AssertRetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate) =>
    RoslynSentinel.Tests.Support.NotFoundMessageAssert.RetryTarget(message, facts, wanted, candidate);

    private static void AssertNoCandidate(string message, IReadOnlyList<IEngineHint> facts, string filePath) =>
    RoslynSentinel.Tests.Support.NotFoundMessageAssert.NoCandidate(message, facts, filePath);

    private static RefactoringSignatureService SignatureTools(InMemoryWorkspace workspace) =>
        Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

    private static SignatureEditEngine CreateSignatureEngine(InMemoryWorkspace workspace) =>
        Support.Basic.TestEngines.SignatureEditEngine(workspace.Manager);

    // ---- MethodSignature view: GetMethodParametersAsync ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task MethodSignatureView_MisspeltMethod_OffersTheNearMethodAndKeepsTheSearchedFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.view, methodName: "ComputeTotl", autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.view, methodName: AlienName, autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.add, methodName: "ComputeTotal", paramName: "rate", paramType: "int", autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.add, methodName: "ComputeTotl", paramName: "extra", paramType: "int", autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.add, methodName: AlienName, paramName: "extra", paramType: "int", autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.remove, methodName: "ComputeTotl", paramName: "tax", autoStage: true));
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
        var result = await TestCall.Run(() => SignatureTools(workspace).MethodSignature(reason: "test message", filePath: workspace.PathOf(FileName), operation: MethodParameterAction.remove, methodName: AlienName, paramName: "tax", autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: "OrderPricingCalculater", baseTypeName: "IDisposable", action: AddRemoveAction.add, autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: AlienName, baseTypeName: "IDisposable", action: AddRemoveAction.add, autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: "OrderPricingCalculater", baseTypeName: "IPriced", action: AddRemoveAction.remove, autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyBaseType(reason: "test message", filePath: workspace.PathOf(FileName), typeName: AlienName, baseTypeName: "IPriced", action: AddRemoveAction.remove, autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.addTopLevelType, namespaceName: "Billing.Ordrs", newMemberSource: "public class Gadget { }", autoStage: true));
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
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.addTopLevelType, namespaceName: AlienName, newMemberSource: "public class Gadget { }", autoStage: true));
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
}
