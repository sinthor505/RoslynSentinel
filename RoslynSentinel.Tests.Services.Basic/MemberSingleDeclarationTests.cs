using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// MemberTool addMember takes one or more member declarations in newMemberSource; replace takes exactly
/// one. A replace source with several members used to be rejected as "not a valid member declaration" (the engine's
/// ContainsDiagnostics check fired before its multi-declaration check, and the tool layer then
/// overwrote the engine message with a hardcoded generic string) - which sent agents off rewriting a
/// perfectly valid member instead of splitting the call. These tests pin the specific message: how
/// many members were found, their names, that the operation takes exactly one, and the recovery path.
/// About the tool's code-correctness, so it runs on an InMemoryWorkspace (no temp directory, MSBuild
/// load or disk write). See ModifyAttributeBatchTests for the pattern.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RefactoringStructuralTools")] // sentinel:auto-category
public class MemberSingleDeclarationTests
{
    private const string FixtureRelativePath = "ContosoOrders.Core/MemberSingleDeclarationFixture.cs";

    private const string FixtureSource = """
    namespace ContosoOrders.Core;

    public class SingleDeclTarget
    {
        public int Alpha() => 1;

        public int Beta() => 2;
    }
    """;

    private static RefactoringStructuralService BuildTools(IWorkspaceManager workspaceManager)
    {
        return RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspaceManager);
    }

    [Test]
    public async Task Replace_WithOneNameMatchAndExtraMembers_ReplacesAndAddsAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test replace with extra members",
            operation: MemberAction.replace,
            filePath: workspace.PathOf(FixtureRelativePath),
            memberName: "Alpha",
            newMemberSource: "public int Alpha() => 10;\n\npublic int Gamma() => 3;\n\nprivate string _delta = \"d\";", autoStage: true));

        Assert.That(result.IsError, Is.False);
        var text = workspace.ReadText(FixtureRelativePath);
        var alpha = text.IndexOf("public int Alpha() => 10;", StringComparison.Ordinal);
        var gamma = text.IndexOf("public int Gamma() => 3;", StringComparison.Ordinal);
        var delta = text.IndexOf("private string _delta = \"d\";", StringComparison.Ordinal);
        var beta = text.IndexOf("public int Beta() => 2;", StringComparison.Ordinal);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(alpha, Is.GreaterThanOrEqualTo(0), "The replacement is in the file.");
            Assert.That(text, Does.Not.Contain("public int Alpha() => 1;"), "The original Alpha is gone.");
            Assert.That(gamma, Is.GreaterThan(alpha), "The added Gamma follows the replaced Alpha.");
            Assert.That(delta, Is.GreaterThan(gamma), "The added _delta follows Gamma in source order.");
            Assert.That(beta, Is.GreaterThan(delta), "The untouched Beta keeps its place after the additions.");
            Assert.That(((AppliedChangeSummary)result.SuccessData!).Description, Does.Contain("Gamma").And.Contain("_delta"), "The success text names the added members.");
        }
    }

    [Test]
    public async Task Replace_WithTwoSameNameSameKindMembers_StillRejectedAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test two same-name replace",
            operation: MemberAction.replace,
            filePath: workspace.PathOf(FixtureRelativePath),
            memberName: "Alpha",
            newMemberSource: "public int Alpha() => 10;\n\npublic int Alpha(int extra) => extra;", autoStage: true));

        Assert.That(result.IsError, Is.True);
        var message = result.ErrorData!.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(message, Does.Contain("2 member declarations"));
            Assert.That(message, Does.Contain("Method 'Alpha'"));
            Assert.That(message, Does.Not.Contain("not a valid member declaration"),
                "Two same-name members must not be misreported as a malformed declaration.");
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "A rejected replace must not write anything.");
    }

    [Test]
    public async Task Replace_WithSingleMalformedMember_StillReportsInvalidDeclarationAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test malformed single replace",
            operation: MemberAction.replace,
            filePath: workspace.PathOf(FixtureRelativePath),
            memberName: "Alpha",
            newMemberSource: "public int Alpha() { return ; + }", autoStage: true));

        Assert.That(!result.IsError, Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("not a valid member declaration"));
            Assert.That(result.ErrorData.Message, Does.Not.Contain("member declarations ("));
        }
    }

    /// <summary>
    /// Eval run 20261112-151531-550 T32: the enclosing type's closing brace pasted after the member gave the generic "not a valid
    /// member declaration"; the specific message names the stray brace and says what to remove. Braces in a string literal do not count.
    /// </summary>
    [Test]
    public async Task Replace_WithStrayClosingBrace_NamesTheExtraBraceAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test stray brace replace",
            operation: MemberAction.replace,
            filePath: workspace.PathOf(FixtureRelativePath),
            memberName: "Alpha",
            newMemberSource: "public string Alpha() { return \"}\"; }\n}", autoStage: true));

        Assert.That(!result.IsError, Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("newMemberSource has an extra or unbalanced '}'"));
            Assert.That(result.ErrorData.Message, Does.Contain("closing brace of the enclosing type"));
            Assert.That(result.ErrorData.Message, Does.Not.Contain("not a valid member declaration"));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "A rejected replace must not write anything.");
    }

    [Test]
    public async Task AddMember_WithStrayClosingBrace_NamesTheExtraBraceAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);
        var before = workspace.ReadText(FixtureRelativePath);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test stray brace add",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "SingleDeclTarget",
            newMemberSource: "public int Gamma() { return 3; }\n}", autoStage: true));

        Assert.That(!result.IsError, Is.False);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
            Assert.That(result.ErrorData.Message, Does.Contain("newMemberSource has an extra or unbalanced '}'"));
        }
        Assert.That(workspace.ReadText(FixtureRelativePath), Is.EqualTo(before), "A rejected addMember must not write anything.");
    }

    [TestCase(null, null)]
    [TestCase("Alpha", null)]
    [TestCase(null, "Beta")]
    public async Task AddMember_WithTwoMembers_AddsBothInOrderAsync(string? insertAfterMemberName, string? insertBeforeMemberName)
    {
        using var workspace = InMemoryWorkspace.Create((FixtureRelativePath, FixtureSource));
        var tools = BuildTools(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(
            reason: "test multi member add",
            operation: MemberAction.addMember,
            filePath: workspace.PathOf(FixtureRelativePath),
            containerName: "SingleDeclTarget",
            insertAfterMemberName: insertAfterMemberName,
            insertBeforeMemberName: insertBeforeMemberName,
            newMemberSource: "public int Gamma() => 3;\n\npublic string Name { get; set; } = \"\";", autoStage: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText(FixtureRelativePath);
        var alpha = text.IndexOf("public int Alpha()", StringComparison.Ordinal);
        var beta = text.IndexOf("public int Beta()", StringComparison.Ordinal);
        var gamma = text.IndexOf("public int Gamma()", StringComparison.Ordinal);
        var name = text.IndexOf("public string Name", StringComparison.Ordinal);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(gamma, Is.GreaterThan(-1), "Gamma was not added.");
            Assert.That(name, Is.GreaterThan(gamma), "Name must follow Gamma.");
            Assert.That(result.IsError, Is.False);
            var description = (result.SuccessData as RoslynSentinel.Engines.Core.EditApplication.AppliedChangeSummary)?.Description ?? string.Empty;
            Assert.That(description, Does.Contain("Added 2 members"));
        }
        if (insertAfterMemberName is null && insertBeforeMemberName is null)
        {
            // No anchor: the declarations are appended after the last member, Beta.
            Assert.That(gamma, Is.GreaterThan(beta));
        }
        else
        {
            // Anchor "Alpha" (insertAfter) and anchor "Beta" (insertBefore) both land between Alpha and Beta.
            using (Assert.EnterMultipleScope())
            {
                Assert.That(gamma, Is.GreaterThan(alpha));
                Assert.That(name, Is.LessThan(beta));
            }
        }
    }
}
