using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// MemberRefactoringEngine.AddMemberAsync / InsertMemberAfterAsync / InsertMemberBeforeAsync and the W-add call-binding gate:
/// an added method or property that would re-point an existing call is refused before anything is written; an add that keeps
/// every binding (or that no call can reach) still succeeds.
/// </summary>
[TestFixture]
[Category("MemberRefactoringEngine")]
[Category("AddMemberCallBinding")]
public class AddMemberCallBindingTests
{
    private IWorkspaceManager _workspaceManager;
    private MemberEditEngine _memberEditEngine;

    private SymbolNavigationEngine _symbolNavigationEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _memberEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.MemberEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private static string Lines(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    private void SetFiles(params (string FileName, string Source)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    private async Task<string> CurrentTextAsync(string fileName)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == fileName);
        return (await document.GetTextAsync()).ToString();
    }

    [Test]
    public async Task AddMember_RebindsExistingCall_RefusedNamingCallAndBindingsAsync()
    {
        var source = Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run() => Save(1);",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Save(int v) { }"));

        Assert.That(error!.Message, Does.Contain("Save(1)"), "The refusal quotes the existing call");
        Assert.That(error.Message, Does.Contain("T.cs:"), "The site is reported with its file and line");
        Assert.That(error.Message, Does.Contain("Save(long)"), "The old binding is named");
        Assert.That(error.Message, Does.Contain("Save(int)"), "The new binding is named");
        Assert.That(error.Message, Does.Contain("cast the captured call's argument to the original parameter type"), "The fix hint offers a cast");
        Assert.That(error.Message, Does.Contain("rename the new member, or cast the captured call's argument to the original parameter type"), "The add refusal offers the add-specific fix");
        Assert.That(error.Message, Does.Not.Contain("leave the member where it is"), "The add refusal must not offer the default leave-in-place fix");
        Assert.That(error.Message, Does.Contain("Nothing was written."));
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task InsertMemberAfterAndBefore_RebindingAdd_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run() => Save(1);",
            "}");
        SetFiles(("T.cs", source));

        var after = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.InsertMemberAfterAsync("T.cs", "T", "Save", "public void Save(int v) { }"));
        Assert.That(after!.Message, Does.Contain("Save(1)"), "insertAfter refusal quotes the existing call");
        Assert.That(after.Message, Does.Contain("Nothing was written."));
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "insertAfter must leave the document unchanged");

        var before = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.InsertMemberBeforeAsync("T.cs", "T", "Run", "public void Save(int v) { }"));
        Assert.That(before!.Message, Does.Contain("Save(1)"), "insertBefore refusal quotes the existing call");
        Assert.That(before.Message, Does.Contain("Nothing was written."));
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "insertBefore must leave the document unchanged");
    }

    [Test]
    public async Task AddInstanceMember_BeatsExistingExtensionCall_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public static class Ext",
            "{",
            "    public static void Save(this T t, int v) { }",
            "}",
            "public class T",
            "{",
            "    public void Run()",
            "    {",
            "        var t = new T();",
            "        t.Save(1);",
            "    }",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Save(int v) { }"));

        Assert.That(error!.Message, Does.Contain("Save(1)"), "The refusal quotes the extension call that the instance member would capture");
        Assert.That(error.Message, Does.Contain("T.cs:"), "The site is reported with its file and line");
        Assert.That(error.Message, Does.Contain("Nothing was written."));
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddOverload_NotCapturingAnyCall_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run()",
            "    {",
            "        Save(1);",
            "        Save(2L);",
            "    }",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Save(string s) { }");

        Assert.That(result.UpdatedText, Does.Contain("public void Save(string s) { }"), "The overload is added");
        Assert.That(result.UpdatedText, Does.Contain("public void Save(long v) { }"), "The existing overload is kept");
        Assert.That(result.UpdatedText, Does.Contain("Save(1);"), "Existing int call is untouched");
        Assert.That(result.UpdatedText, Does.Contain("Save(2L);"), "Existing long call is untouched");
    }

    [Test]
    public async Task AddOverload_WithNameofOfMethodGroup_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public string Name => nameof(Save);",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Save(string s) { }");

        Assert.That(result.UpdatedText, Does.Contain("public void Save(string s) { }"), "The overload is added");
        Assert.That(result.UpdatedText, Does.Contain("nameof(Save)"), "The nameof stays as written");
    }

    [Test]
    public async Task NameAppearsAsync_ReturnsFalseForUnusedName_TrueForUsedName()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run() => Save(1);",
            "}")));
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        Assert.That(await AddMemberCallBindingCheck.NameAppearsAsync(solution, "Unused"), Is.False, "A name in no document cannot be captured");
        Assert.That(await AddMemberCallBindingCheck.NameAppearsAsync(solution, "Save"), Is.True, "A name in a document must be checked");
    }

    [Test]
    public async Task AddUniquelyNamedMethod_SkipsCheckAndSucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Run() { }",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Uniquely() { }");

        Assert.That(result.UpdatedText, Does.Contain("public void Uniquely() { }"), "The method is added");
    }

    [Test]
    public async Task CheckAsync_NameOnlyInCommentStringAndDeclaration_IsOkWithNoSitesChecked()
    {
        var source = Lines(
            "public class T",
            "{",
            "    // Save(1) is mentioned only in this comment",
            "    public string Text => \"Save(2)\";",
            "    public void Save(long v) { }",
            "}");
        var updated = Lines(
            "public class T",
            "{",
            "    // Save(1) is mentioned only in this comment",
            "    public string Text => \"Save(2)\";",
            "    public void Save(long v) { }",
            "    public void Save(int v) { }",
            "}");
        SetFiles(("T.cs", source));
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.Single().Documents.Single(d => d.Name == "T.cs");
        var root = await document.GetSyntaxRootAsync();
        var container = root!.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        var newMember = SyntaxFactory.ParseMemberDeclaration("public void Save(int v) { }")!;

        var check = await AddMemberCallBindingCheck.CheckAsync(solution, document.Id, container, newMember, container.Members.Count, updated);

        Assert.That(check.Status, Is.EqualTo(CallBindingCheckStatus.Clean), "A name with no bound call cannot be re-pointed");
        Assert.That(check.IsRefusal, Is.False);
        Assert.That(check.SitesChecked, Is.EqualTo(0), "Comments, strings and declarations are not call sites");
    }

    [Test]
    public async Task AddProperty_HidingBaseMemberThatExistingCodeReads_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class Base",
            "{",
            "    public int Count { get; }",
            "}",
            "public class Derived : Base",
            "{",
            "    public int Read() => Count;",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "Derived", "public int Count => 0;"));

        Assert.That(error!.Message, Does.Contain("'Count'"), "The refusal names the property");
        Assert.That(error.Message, Does.Contain("T.cs:"), "The site is reported with its file and line");
        Assert.That(error.Message, Does.Contain("Nothing was written."));
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddProperty_CollidingWithNothing_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Run() { }",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public int Total { get; set; }");

        Assert.That(result.UpdatedText, Does.Contain("public int Total { get; set; }"), "The property is added");
    }

    // The constructor refusal wording: rename does not apply, so the fix offers the cast or a different parameter list.
    private static void AssertConstructorRefusal(InvalidArgumentException error, string callText, string oldBinding, string newBinding)
    {
        Assert.That(error.Message, Does.Contain(callText), "The refusal quotes the existing call");
        Assert.That(error.Message, Does.Contain("T.cs:"), "The site is reported with its file and line");
        Assert.That(error.Message, Does.Contain(oldBinding), "The old binding is named");
        Assert.That(error.Message, Does.Contain(newBinding), "The new binding is named");
        Assert.That(error.Message, Does.Contain("cast the captured call's argument to the original parameter type, or change the new constructor's parameters"), "The fix offers the cast or a different parameter list");
        Assert.That(error.Message, Does.Not.Contain("rename the new member"), "A constructor cannot be renamed");
        Assert.That(error.Message, Does.Contain("Nothing was written."));
    }

    [Test]
    public async Task AddConstructor_RebindsExistingObjectCreation_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "    public static CtorRb Make() => new CtorRb(\"x\");",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(string s) { }"));

        AssertConstructorRefusal(error!, "new CtorRb(\"x\")", "CtorRb(object)", "CtorRb(string)");
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddConstructor_RebindsTargetTypedNew_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "    public static CtorRb Make()",
            "    {",
            "        CtorRb x = new(\"x\");",
            "        return x;",
            "    }",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(string s) { }"));

        AssertConstructorRefusal(error!, "new(\"x\")", "CtorRb(object)", "CtorRb(string)");
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddConstructor_RebindsThisInitializer_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "    public CtorRb() : this(\"x\") { }",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(string s) { }"));

        AssertConstructorRefusal(error!, "this(\"x\")", "CtorRb(object)", "CtorRb(string)");
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddConstructor_RebindsDerivedBaseInitializer_RefusedAndNothingWrittenAsync()
    {
        var source = Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "}",
            "public class Derived : CtorRb",
            "{",
            "    public Derived() : base(\"x\") { }",
            "}");
        SetFiles(("T.cs", source));

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(string s) { }"));

        AssertConstructorRefusal(error!, "base(\"x\")", "CtorRb(object)", "CtorRb(string)");
        Assert.That(await CurrentTextAsync("T.cs"), Is.EqualTo(source), "The document must be unchanged after a refused add");
    }

    [Test]
    public async Task AddConstructor_UnrelatedArity_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "    public CtorRb() : this(\"x\") { }",
            "    public static CtorRb Make() => new CtorRb(\"y\");",
            "}",
            "public class Derived : CtorRb",
            "{",
            "    public Derived() : base(\"z\") { }",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(int a, int b) { }");

        Assert.That(result.UpdatedText, Does.Contain("public CtorRb(int a, int b) { }"), "The constructor is added");
        Assert.That(result.UpdatedText, Does.Contain("new CtorRb(\"y\")"), "The existing creation is untouched");
    }

    [Test]
    public async Task AddConstructor_NotCapturingTheExistingCall_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class CtorRb",
            "{",
            "    public CtorRb(object o) { }",
            "    public static CtorRb Make() => new CtorRb(1);",
            "}")));

        // new CtorRb(1) binds CtorRb(object) both before and after: CtorRb(string) does not accept an int.
        var result = await _memberEditEngine.AddMembersAsync("T.cs", "CtorRb", "public CtorRb(string s) { }");

        Assert.That(result.UpdatedText, Does.Contain("public CtorRb(string s) { }"), "The constructor is added");
    }

    [Test]
    public async Task AddMember_CallThatNeverBound_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Run() => Helper(1);",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Helper(int v) { }");

        Assert.That(result.UpdatedText, Does.Contain("public void Helper(int v) { }"), "The helper is added");
    }

    [Test]
    public async Task AddOverload_CallWithWrongArityBeforeTheOverload_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Save(int a) { }",
            "    public void Run() => Save(1, 2);",
            "}")));

        var result = await _memberEditEngine.AddMembersAsync("T.cs", "T", "public void Save(int a, int b) { }");

        Assert.That(result.UpdatedText, Does.Contain("public void Save(int a, int b) { }"), "The overload is added");
    }

    [Test]
    public async Task CheckAsync_OnlySiteThatBoundBeforeIsReported_Async()
    {
        var source = Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run() => Save(1);",
            "    public void Run2() => Save(1, 2);",
            "}");
        var updated = Lines(
            "public class T",
            "{",
            "    public void Save(long v) { }",
            "    public void Run() => Save(1);",
            "    public void Run2() => Save(1, 2);",
            "    public void Save(int v) { }",
            "    public void Save(int a, int b) { }",
            "}");
        SetFiles(("T.cs", source));
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.Single().Documents.Single(d => d.Name == "T.cs");
        var root = await document.GetSyntaxRootAsync();
        var container = root!.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        var newMembers = new[]
        {
            SyntaxFactory.ParseMemberDeclaration("public void Save(int v) { }")!,
            SyntaxFactory.ParseMemberDeclaration("public void Save(int a, int b) { }")!,
        };

        var check = await AddMemberCallBindingCheck.CheckAsync(solution, document.Id, container, newMembers, container.Members.Count, updated);

        Assert.That(check.Discrepancies.Select(d => d.CallText).ToList(), Is.EqualTo(new[] { "Save(1)" }), "Only the site that bound to Save(long) is re-pointed; the Save(1, 2) site was unbound and may bind to the new overload");
    }

    [Test]
    public async Task ReplaceMemberWithAdditions_LocalFunctionMovedToTypeMember_SucceedsAsync()
    {
        SetFiles(("T.cs", Lines(
            "public class T",
            "{",
            "    public void Run()",
            "    {",
            "        int Helper(int v) => v;",
            "        Helper(1);",
            "    }",
            "}")));

        var result = await _memberEditEngine.ReplaceMemberWithAdditionsAsync("T.cs", "Run", Lines(
            "public void Run()",
            "{",
            "    Helper(1);",
            "}",
            "private int Helper(int v) => v;"));

        Assert.That(result.UpdatedText, Does.Contain("private int Helper(int v) => v;"), "The helper is added as a type member");
    }
}
