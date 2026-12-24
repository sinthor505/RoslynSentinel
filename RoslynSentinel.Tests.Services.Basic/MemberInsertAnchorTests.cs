using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tool-level tests for the addMember insert anchors (insertAfterMemberName / insertBeforeMemberName) that
/// replaced the old position string. Covers the InvalidArgument validation (both anchors, anchor on a non-addMember
/// operation, anchor on addTopLevelType), the not-found and ambiguous anchor outcomes on a class and an enum, the
/// literal-name rule ("after:X" is a name), the happy paths and append. Every failure must write nothing.
/// Runs on an InMemoryWorkspace, so the file on disk is the workspace text.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")] // sentinel:auto-category


public class MemberInsertAnchorTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/MemberInsertAnchorFixture.cs";

    private const string FixtureSource = """
    namespace ContosoOrders.Core;

    public enum OrderState
    {
        Pending,
        Shipped
    }

    public class AnchorTarget
    {
        public int Existing() => 1;

        public int Save(int value) => value;

        public int Save(string value) => value.Length;

        public static AnchorTarget operator +(AnchorTarget a, AnchorTarget b) => a;
    }
    """;

    private static RefactoringStructuralService BuildTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    [Test]
    public async Task Member_AddWithBothAnchors_ReturnsInvalidArgumentAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test both insert anchors outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "Existing",
            insertBeforeMemberName: "Save", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "two anchors must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData?.Message, Does.Contain("cannot both be set"));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a rejected add must not write");
    }

    [TestCase(MemberAction.view)]
    [TestCase(MemberAction.remove)]
    [TestCase(MemberAction.replace)]
    public async Task Member_InsertAnchorOnNonAddOperation_ReturnsInvalidArgumentNamingOperationAndWritesNothingAsync(MemberAction operation)
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test insert anchor on non-add operation outcome",
            operation: operation,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            memberName: "Existing",
            newMemberSource: "public int Existing() => 2;",
            insertAfterMemberName: "Save", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an insert anchor on a non-addMember operation must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData?.Message, Does.Contain($"'{operation}'"), "the message must name the operation");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a rejected call must not write");
    }

    [Test]
    public async Task Member_AddTopLevelTypeWithAnchor_ReturnsInvalidArgumentAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test addTopLevelType with insert anchor outcome",
            operation: MemberAction.addTopLevelType,
            filePath: workspace.PathOf(FixtureRelativePath),
            newMemberSource: "public class Extra { }",
            insertAfterMemberName: "Existing", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an anchor on addTopLevelType must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData?.Message, Does.Contain("'addTopLevelType'"), "the message must name the operation");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a rejected call must not write");
    }

    [Test]
    public async Task Member_AddWithUnknownAnchor_ReturnsNotFoundNamingAnchorContainerAndHintAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test unknown insert anchor outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "Missing", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an anchor that does not exist must be an error, not an append");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("'Missing'"), "the message must name the anchor");
            Assert.That(result.ErrorData?.Message, Does.Contain("'AnchorTarget'"), "the message must name the container");
            Assert.That(result.ErrorData?.Message, Does.Contain("cannot be an anchor"), "operators, indexers, events and delegates are named as non-anchors");
        }
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FixtureRelativePath));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found anchor must not write");
    }

    [Test]
    public async Task Member_AddWithTypoAnchor_SuggestsSimilarMemberAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test typo insert anchor candidate outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "Existng", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "a typo anchor must be an error, not an append");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("'Existng'"), "the message must name the anchor");
            Assert.That(result.ErrorData?.Message, Does.Contain("Did you mean 'Existing'"), "the similar member must be suggested");
            Assert.That(result.ErrorData?.Message, Does.Contain("insertAfterMemberName"), "the suggestion must name the parameter to retry with");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found anchor must not write");
    }

    [Test]
    public async Task Member_AddWithAnchorWithNoSimilarMember_SaysNoCandidateAndStatesItDoesNotExistAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test no-candidate insert anchor outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "Archive", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an anchor with no similar member must be an error, not an append");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("has a similar name to 'Archive'"), "the message must say no similar member exists");
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("Did you mean"), "no suggestion when nothing is similar");
            Assert.That(result.ErrorData?.Message, Does.Contain("'Archive' is not among those members, so it does not exist in 'AnchorTarget'."), "the message must state the anchor does not exist in the container");
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("tell the user"), "the message must not carry policy");
            Assert.That(result.ErrorData?.Message, Does.Not.Contain("You MUST"), "the message must not use mandatory wording");
        }
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FixtureRelativePath));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found anchor must not write");
    }

    [Test]
    public async Task Member_AddWithTypoContainer_SuggestsTypeAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test typo container candidate outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTargt",
            newMemberSource: "public int Added() => 3;", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "a typo container must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("Did you mean 'AnchorTarget'"), "the similar type must be suggested");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found container must not write");
    }

    [Test]
    public async Task Member_AddWithUnknownContainer_ListsDeclaredTypesAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test unknown container with no similar type outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "ShippingLabelPrinter",
            newMemberSource: "public int Added() => 3;", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an unknown container must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>(), Is.Empty, "no declared type is similar, so no retry row");
        }
        // TODO: SIGNAL-GAP: the declared-type listing ("Types declared here") is message text only; no fact carries the type names (SyntaxTargetMessages.cs:286).
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FixtureRelativePath));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found container must not write");
    }

    [Test]
    public async Task Member_AddWithPrefixedAnchorValue_TreatsValueAsLiteralNameAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test prefixed anchor value outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "after:Existing", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "a prefixed value is a literal name and must not resolve to Existing");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("'after:Existing'"), "the message must quote the value as the literal name");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found anchor must not write");
    }

    [Test]
    public async Task Member_AddWithOverloadedAnchor_ReturnsAmbiguousListingBothSignaturesAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test overloaded insert anchor outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Added() => 3;",
            insertAfterMemberName: "Save", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an overloaded anchor must be an error");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
            Assert.That(result.ErrorData?.Message, Does.Contain("matches 2 members"));
            Assert.That(result.ErrorData?.Message, Does.Contain("Save(int value)"), "the first overload must be listed");
            Assert.That(result.ErrorData?.Message, Does.Contain("Save(string value)"), "the second overload must be listed");
        }
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FixtureRelativePath));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "an ambiguous anchor must not write");
    }

    [Test]
    public async Task Member_AddToEnumWithUnknownAnchor_ReturnsNotFoundAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test enum container unknown anchor outcome",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "OrderState",
            newMemberSource: "Cancelled",
            insertAfterMemberName: "Missing", autoStage: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True, "an unknown enum anchor must be an error, not an append");
            Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
            Assert.That(result.ErrorData?.Message, Does.Contain("not found in enum"));
            Assert.That(result.ErrorData?.Message, Does.Contain("'OrderState'"));
        }
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FixtureRelativePath));
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "a not-found enum anchor must not write");
    }

    [Test]
    public async Task Member_AddWithInsertAfterAnchor_PlacesMemberAfterAnchorAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test insertAfterMemberName happy path",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int After() => 4;",
            insertAfterMemberName: "Existing", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText(FixtureRelativePath);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text.IndexOf("public int After()", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("public int Existing()", StringComparison.Ordinal)));
            Assert.That(text.IndexOf("public int After()", StringComparison.Ordinal), Is.LessThan(text.IndexOf("public int Save(int value)", StringComparison.Ordinal)));
        }
    }

    [Test]
    public async Task Member_AddWithInsertBeforeAnchor_PlacesMemberBeforeAnchorAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test insertBeforeMemberName happy path",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Before() => 5;",
            insertBeforeMemberName: "Existing", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText(FixtureRelativePath);
        Assert.That(text.IndexOf("public int Before()", StringComparison.Ordinal), Is.LessThan(text.IndexOf("public int Existing()", StringComparison.Ordinal)));
    }

    [Test]
    public async Task Member_AddWithNoAnchor_AppendsToEndOfContainerAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test addMember without anchors appends",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "AnchorTarget",
            newMemberSource: "public int Tail() => 6;", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText(FixtureRelativePath);
        Assert.That(text.IndexOf("public int Tail()", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("operator +", StringComparison.Ordinal)));
    }
}
