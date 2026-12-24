using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the MemberRefactoringEngine class, enum, constructor-parameter and enum-member lookups that moved onto
// MemberRefactoringNotFound (plan_not_found_error_orientation, Step 5c sweep slice A). Each producer is driven through the tool that
// reaches it: a near-miss name gets the ranked "Did you mean" candidate with its retry, an unrelated name gets the no-similar-name fact
// and the no-similar-name fact, and a refused edit writes nothing. Facts and options only: no policy wording, no bare "not found.".
// Engine-direct (no tool reaches the site):
//  - PreviewInstanceMoveCallSitesAsync class lookup: MoveMemberAsync resolves the same class first, so only the engine reaches it.
//  - RemoveEnumMemberAsync / ReplaceEnumMemberAsync member lookup: the Member tool only calls them for a member name it already found
//    inside an enum, so the tool cannot supply a missing member.
// Not tested (unreachable by construction, converted for consistency): the MoveMembersToBaseType base-class lookup (the class node is
// looked up in the file the base symbol came from) and the two same-file re-lookups in MoveInstanceMembersAsync (the class was already
// resolved at the top of MoveMemberAsync).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberRefactoringMissClassEnumTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        public class OrderPricingCalculator
        {
            private readonly int _rate;

            public OrderPricingCalculator(int rate, string currency)
            {
                _rate = rate;
            }

            public OrderPricingCalculator(int rate)
            {
                _rate = rate;
            }

            public int Total => _rate;
        }

        public enum OrderStatus
        {
            Pending,
            Shipped,
            Delivered
        }

        public class Target
        {
        }
        """;

    private static int FixtureLineOf(string snippet) => Fixture.Split('\n').ToList().FindIndex(l => l.Contains(snippet, StringComparison.Ordinal)) + 1;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    // Scoped routes (enum member, constructor parameter, attribute) carry the near name in this sentence and as a RetryTargetHint fact; modifier and base-type routes return only the sentence.
    private static void AssertCandidate(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate, string paramName)
    {
        Assert.That(message, Does.Contain($"Did you mean '{candidate}'? Retry with {paramName}: '{candidate}'."));
        AssertRetryTarget(message, facts, wanted, candidate);
    }

    // The near name of a file-wide lookup (class, enum) is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    private static void AssertRetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate)
    {
        var retry = facts?.OfType<RetryTargetHint>().SingleOrDefault(hint => hint.CorrectedValue == candidate);
        Assert.That(retry, Is.Not.Null, $"A RetryTargetHint offers '{candidate}'.");
        Assert.That(retry!.FailedValue, Is.EqualTo(wanted));
        Assert.That(retry.Selection.Name, Is.EqualTo(candidate));
        AssertFactsAndOptionsOnly(message);
    }

    // A null facts argument marks a route that sets no DeclarationNotFoundHint on its error (the fact is not reachable at this layer).
    private static void AssertNoCandidate(string message, IReadOnlyList<IEngineHint>? facts, string filePath)
    {
        if (facts is null)
        {
            // TODO: SIGNAL-GAP: these routes set no Facts (DeclarationNotFoundHint); pin the shared sentence's head until they do.
            Assert.That(message, Does.Contain("similar name"));
        }
        else
        {
            DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        }

        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    private static RefactoringSignatureService SignatureTools(InMemoryWorkspace workspace) =>
        Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

    private static MemberMoveEngine CreateMoveEngine(InMemoryWorkspace workspace)
    {
        return Support.Basic.TestTools.Create<MemberMoveEngine>(workspace.Manager);
    }

    private static EnumMemberEditEngine CreateEnumMemberEditEngine(InMemoryWorkspace workspace)
    {
        return Support.Basic.TestTools.Create<EnumMemberEditEngine>(workspace.Manager);
    }

    // ---- ConstructorParameter add: class lookup (ResolveAddConstructorTargetClass) ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterAdd_MisspeltClass_OffersTheNearClassAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.add, className: "OrderPricingCalculater", paramName: "tax", paramType: "int", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterAdd_NoSimilarClass_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.add, className: AlienName, paramName: "tax", paramType: "int", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- ConstructorParameter remove: class lookup, parameter lookup, snippet outside constructors ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterRemove_MisspeltClass_OffersTheNearClassAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.remove, className: "OrderPricingCalculater", paramName: "rate", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterRemove_NoSimilarClass_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.remove, className: AlienName, paramName: "rate", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterRemove_MisspeltParameter_OffersTheNearParameterAndListsTheConstructorParameters()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.remove, className: "OrderPricingCalculator", paramName: "curency", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertCandidate(message, result.ErrorData?.Facts, "curency", "currency", "paramName");
        Assert.That(message, Does.Contain("Declared in the constructors of 'OrderPricingCalculator': rate, currency."));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    [Category("MessageTextSubject")]
    public async Task ConstructorParameterRemove_NoSimilarParameter_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.remove, className: "OrderPricingCalculator", paramName: AlienName, autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, null, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // The contextSnippet-outside-constructors producer has a single shape (it is not a name miss), so it has one test.
    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterRemove_SnippetOutsideEveryConstructor_NamesTheConstructorLinesAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.remove, className: "OrderPricingCalculator", paramName: "rate", contextSnippet: "public int Total => _rate;", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("contextSnippet is not inside any constructor of 'OrderPricingCalculator' that declares parameter 'rate'."));
        Assert.That(message, Does.Contain($"Constructors declaring 'rate' start at line {FixtureLineOf("public OrderPricingCalculator(int rate, string currency)")}, {FixtureLineOf("public OrderPricingCalculator(int rate)")}."));
        Assert.That(result.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>().Single().StartLine, Is.EqualTo(FixtureLineOf("public OrderPricingCalculator(int rate, string currency)")));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- ConstructorParameter view: GetConstructorParametersAsync class lookup (keeps the search-scope fact it always stated) ----

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterView_MisspeltClass_OffersTheNearClassAndKeepsTheSearchedFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.view, className: "OrderPricingCalculater", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertRetryTarget(message, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(message, Does.Contain("Searched class, interface, struct, record and enum declarations matching this name"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ConstructorParameterView_NoSimilarClass_StatesTheNoCandidateFactAndKeepsTheSearchedFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await TestCall.Run(() => SignatureTools(workspace).ConstructorParameter(reason: "test message", filePath: workspace.PathOf(FileName), operation: AddRemoveViewAction.view, className: AlienName, autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message ?? string.Empty;
        AssertNoCandidate(message, result.Facts, workspace.PathOf(FileName));
        Assert.That(message, Does.Contain("Searched class, interface, struct, record and enum declarations matching this name"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    // ---- ModifyEnum: enum lookup ----

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyEnum_MisspeltEnum_OffersTheNearEnumAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyEnum(reason: "test message", filePath: workspace.PathOf(FileName), enumName: "OrderStatu", values: "Pending,Shipped,Delivered", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderStatu", "OrderStatus");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task ModifyEnum_NoSimilarEnum_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.ModifyEnum(reason: "test message", filePath: workspace.PathOf(FileName), enumName: AlienName, values: "Pending", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused edit must not write the file.");
    }

    // ---- MoveMember: class lookup (MoveMemberAsync) ----

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_MisspeltClass_OffersTheNearClassAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "OrderPricingCalculater", memberNames: ["Total"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertRetryTarget(result.ErrorData?.Message ?? string.Empty, result.ErrorData?.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused move must not write the file.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NoSimilarClass_StatesTheNoCandidateFactAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: AlienName, memberNames: ["Total"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        AssertNoCandidate(result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused move must not write the file.");
    }

    // ---- Engine-direct: PreviewInstanceMoveCallSitesAsync class lookup (no tool of its own) ----

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task PreviewInstanceMoveCallSites_MisspeltClass_ThrowsNotFoundWithTheNearClassCandidate()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMoveEngine(workspace).PreviewInstanceMoveCallSitesAsync(workspace.PathOf(FileName), "OrderPricingCalculater", ["Total"], "Target"));
        AssertRetryTarget(ex!.Message, ex.Facts, "OrderPricingCalculater", "OrderPricingCalculator");
        Assert.That(ex.MissingTargetKind, Is.EqualTo("class"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("OrderPricingCalculater"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task PreviewInstanceMoveCallSites_NoSimilarClass_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMoveEngine(workspace).PreviewInstanceMoveCallSitesAsync(workspace.PathOf(FileName), AlienName, ["Total"], "Target"));
        AssertNoCandidate(ex!.Message, ex.Facts, workspace.PathOf(FileName));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("class"));
    }

    // ---- Engine-direct: RemoveEnumMemberAsync / ReplaceEnumMemberAsync member lookup (the Member tool only reaches them for a member it already found) ----

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task RemoveEnumMember_MisspeltMember_ThrowsNotFoundWithTheNearMemberAndTheEnumMembers()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateEnumMemberEditEngine(workspace).RemoveEnumMemberAsync(workspace.PathOf(FileName), "OrderStatus", "Shiped"));
        AssertCandidate(ex!.Message, ex.Facts, "Shiped", "Shipped", "memberName");
        Assert.That(ex.Message, Does.Contain("Declared in enum 'OrderStatus': Pending, Shipped, Delivered."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Shiped"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    [Category("MessageTextSubject")]
    public async Task RemoveEnumMember_NoSimilarMember_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateEnumMemberEditEngine(workspace).RemoveEnumMemberAsync(workspace.PathOf(FileName), "OrderStatus", AlienName));
        AssertNoCandidate(ex!.Message, null, workspace.PathOf(FileName));
        Assert.That(ex.Message, Does.Contain($"'{AlienName}' is not among them, so it does not exist in enum 'OrderStatus'."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ReplaceEnumMember_MisspeltMember_ThrowsNotFoundWithTheNearMemberAndTheEnumMembers()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateEnumMemberEditEngine(workspace).ReplaceEnumMemberAsync(workspace.PathOf(FileName), "OrderStatus", "Shiped", "Dispatched"));
        AssertCandidate(ex!.Message, ex.Facts, "Shiped", "Shipped", "memberName");
        Assert.That(ex.Message, Does.Contain("Declared in enum 'OrderStatus': Pending, Shipped, Delivered."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    [Category("MessageTextSubject")]
    public async Task ReplaceEnumMember_NoSimilarMember_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateEnumMemberEditEngine(workspace).ReplaceEnumMemberAsync(workspace.PathOf(FileName), "OrderStatus", AlienName, "Dispatched"));
        AssertNoCandidate(ex!.Message, null, workspace.PathOf(FileName));
        Assert.That(ex.Message, Does.Contain($"'{AlienName}' is not among them, so it does not exist in enum 'OrderStatus'."));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("enum member"));
    }
}
