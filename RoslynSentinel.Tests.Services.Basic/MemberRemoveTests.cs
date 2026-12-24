using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) Member add/remove tests split out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberRemoveTests
{
    private static readonly string SimpleSource = Sources.Order;

    // Concatenates every document's text so a test can assert a declaration is gone from the whole solution.
    private static string AllText(InMemoryWorkspace workspace)
    {
        var solution = workspace.Manager.CurrentSolution!;
        return string.Join("\n", solution.Projects
            .SelectMany(p => p.Documents)
            .Select(d => d.GetTextAsync().GetAwaiter().GetResult().ToString()));
    }

    // --- AddMemberToClass ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task AddMemberToClass_ValidClass_AddsTagPropertyToOrder()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", SimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.addMember, containerName: "Order", newMemberSource: "public string Tag { get; set; }", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Order.cs"), Does.Contain("public string Tag { get; set; }"));
    }

    // --- RemoveMember ---
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_ValidMember_RemovesGetLabelAndKeepsSibling()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", SimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.remove, containerName: "Order", memberName: "GetLabel", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var orderText = workspace.ReadText("Order.cs");
        Assert.That(orderText, Does.Not.Contain("public string GetLabel()"));
        Assert.That(orderText, Does.Contain("public string GetStatus()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_ZeroReferences_SucceedsAsBefore()
    {
        // GetLabel has no callers in SimpleSource, so the default precheck must let it through.
        using var workspace = InMemoryWorkspace.Create(("Order.cs", SimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Order.cs"), operation: MemberAction.remove, containerName: "Order", memberName: "GetLabel", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var orderText = workspace.ReadText("Order.cs");
        Assert.That(orderText, Does.Not.Contain("public string GetLabel()"));
        Assert.That(orderText, Does.Contain("public string GetStatus()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_HasCaller_RefusedByDefault_ListsCaller()
    {
        var source = Crlf("""
            namespace TestProj;

            public class Helper
            {
                public string GetName() => "Test";

                public void UseHelper()
                {
                    var name = GetName();
                }
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", autoStage: true));
        Assert.That(result.IsError, Is.True, "A member with a real caller must be refused by default.");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("caller"));
        Assert.That(result.Code, Is.EqualTo("TargetIneligible"));
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("TargetIneligible"));
        Assert.That(workspace.ReadText("Helper.cs"), Does.Contain("public string GetName()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_ManyCallers_RefusalListsAtMostTenAndMarksTheRest()
    {
        // The refusal embeds the caller list; a heavily used member must not produce an unbounded error.
        const int callerCount = 12;
        var callers = string.Join("\r\n", Enumerable.Range(0, callerCount).Select(i => $"    public void Use{i}() {{ var n = GetName(); }}"));
        var source = "namespace TestProj;\r\n\r\npublic class Helper\r\n{\r\n    public string GetName() => \"Test\";\r\n\r\n" + callers + "\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", autoStage: true));
        Assert.That(result.IsError, Is.True, "A member with callers must be refused by default.");
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain($"{callerCount} caller(s)"), "The count in the message stays the full count.");
        Assert.That(message, Does.Contain("(+2 more)"), "Callers beyond the first 10 are summarized as a count.");
        Assert.That(System.Text.RegularExpressions.Regex.Matches(message, "\"CallerMethod\"").Count, Is.EqualTo(10), "Only the first 10 callers are serialized.");
        Assert.That(message.Length, Is.LessThan(4000), "The refusal stays bounded.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_FifteenHundredCallers_RefusalStaysBounded()
    {
        // A Member(remove) on a heavily used member once returned a 425 KB error ("1006 caller(s)") listing every caller;
        // this pins the caller list at 10 entries and the whole refusal (Message + Detail) under 8 KB.
        const int callerCount = 1500;
        var callers = string.Join("\r\n", Enumerable.Range(0, callerCount).Select(i => $"    public void Use{i}() {{ var n = GetName(); }}"));
        var source = "namespace TestProj;\r\n\r\npublic class Helper\r\n{\r\n    public string GetName() => \"Test\";\r\n\r\n" + callers + "\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", autoStage: true));
        var message = result.ErrorData?.Message ?? string.Empty;
        var detailLength = result.ErrorData?.Detail?.Length ?? 0;
        var diag = $"messageLen={message.Length} detailLen={detailLength} head={message.Substring(0, Math.Min(300, message.Length))}";
        Assert.That(result.IsError, Is.True, diag);
        Assert.That(message, Does.Contain($"{callerCount} caller(s)"), diag);
        Assert.That(System.Text.RegularExpressions.Regex.Matches(message, "\"CallerMethod\"").Count, Is.LessThanOrEqualTo(10), diag);
        Assert.That(message.Length + detailLength, Is.LessThan(8192), diag);
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_OneMethodWithFifteenHundredCalls_RefusalStaysBounded()
    {
        // Same bound as the many-callers case, but one caller method holds 1500 call sites; the refusal must stay under 8 KB.
        const int callSiteCount = 1500;
        var lines = string.Join("\r\n", Enumerable.Range(0, callSiteCount).Select(i => $"        var n{i} = GetName();"));
        var source = "namespace TestProj;\r\n\r\npublic class Helper\r\n{\r\n    public string GetName() => \"Test\";\r\n\r\n    public void Use()\r\n    {\r\n" + lines + "\r\n    }\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", autoStage: true));
        var message = result.ErrorData?.Message ?? string.Empty;
        var detailLength = result.ErrorData?.Detail?.Length ?? 0;
        var countText = System.Text.RegularExpressions.Regex.Match(message, @"\d+ caller\(s\)").Value;
        var diag = $"messageLen={message.Length} detailLen={detailLength} countText='{countText}' head={message.Substring(0, Math.Min(300, message.Length))}";
        Assert.That(result.IsError, Is.True, diag);
        Assert.That(message, Does.Contain("1500 caller(s)"), diag);
        Assert.That(System.Text.RegularExpressions.Regex.Matches(message, "\"CallerMethod\"").Count, Is.LessThanOrEqualTo(10), diag);
        Assert.That(message.Length + detailLength, Is.LessThan(8192), diag);
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_HasCaller_SkipPrecheckTrue_StillRefusedByEngineCallerCheck()
    {
        // skipPrecheck: true bypasses only the tool-level (callers+implementations) precheck ->
        // BasicRefactoringEngine.RemoveMemberAsync's own pre-existing, unconditional caller check
        // (SymbolFinder-based, no bypass) still applies underneath, so a member with a real caller
        // is never truly force-removable. This matches the existing engine-level contract
        // (BUG_60_RemoveMember_ErrorsWhenMemberIsUsed) rather than superseding it.
        var source = Crlf("""
            namespace TestProj;

            public class Helper
            {
                public string GetName() => "Test";

                public void UseHelper()
                {
                    var name = GetName();
                }
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", skipPrecheck: true, autoStage: true));
        Assert.That(result.IsError, Is.True, "The engine's own caller check still applies even with skipPrecheck: true.");
        Assert.That(workspace.ReadText("Helper.cs"), Does.Contain("public string GetName()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_HasCaller_RefusedByDefault_MessageScopesSkipPrecheck()
    {
        var source = Crlf("""
            namespace TestProj;

            public class Helper
            {
                public string GetName() => "Test";

                public void UseHelper()
                {
                    var name = GetName();
                }
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", autoStage: true));
        Assert.That(result.IsError, Is.True, "A member with a real caller must be refused by default.");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("skipPrecheck"));
        Assert.That(result.ErrorData!.Message, Does.Contain("only this caller/implementation precheck"));
        Assert.That(result.ErrorData!.Message, Does.Contain("crefs"));
        Assert.That(workspace.ReadText("Helper.cs"), Does.Contain("public string GetName()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_HasCaller_SkipPrecheckTrue_EngineRefusalNamesSymbolFinderAndCrefs()
    {
        var source = Crlf("""
            namespace TestProj;

            public class Helper
            {
                public string GetName() => "Test";

                public void UseHelper()
                {
                    var name = GetName();
                }
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "GetName", skipPrecheck: true, autoStage: true));
        Assert.That(result.IsError, Is.True, "The engine's own usage check still applies even with skipPrecheck: true.");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.Message, Does.Contain("SymbolFinder"));
        Assert.That(result.ErrorData!.Message, Does.Contain("cref"));
        Assert.That(workspace.ReadText("Helper.cs"), Does.Contain("public string GetName()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_HasImplementationOnly_SkipPrecheckTrue_BypassesToolLevelCheck()
    {
        // An overridden virtual member isn't caught by the engine's caller-only SymbolFinder check,
        // so the default (skipPrecheck: false) refusal here can only be coming from the tool-level
        // precheck. With skipPrecheck: true that precheck is bypassed -> removal still fails, but for
        // a different reason (the compile-validation safety net catching the override that no longer
        // has a base member, CS0115), demonstrating skipPrecheck actually skips the precheck.
        var source = Crlf("""
            namespace TestProj;

            public class BaseGreeter
            {
                public virtual string Greet() => "base";
            }

            public class Greeter : BaseGreeter
            {
                public override string Greet() => "hello";
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var refused = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "BaseGreeter", memberName: "Greet", autoStage: true));
        Assert.That(refused.IsError, Is.True, "An overridden member's implementation must be caught by the default precheck.");
        Assert.That(refused.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible), "Default refusal must come from the tool-level precheck, which refuses with InvalidArgument.");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public virtual string Greet()"));

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "BaseGreeter", memberName: "Greet", skipPrecheck: true, autoStage: true));
        Assert.That(result.IsError, Is.True, "Removing a base member that an override still needs breaks compilation - the separate compile-validation safety net catches it.");
        Assert.That(result.ErrorData!.Detail, Does.Contain("CS0115"), "With skipPrecheck: true, the refusal reason must shift from the precheck to compile validation, proving the precheck itself was skipped. The diagnostic text lives in .Detail, not .Message.");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public virtual string Greet()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_ImplementationOfInterfaceMember_WithContainer_IsRefusedByCompileValidation()
    {
        // The precheck no longer resolves the interface member for a named implementing type, so compile validation is what refuses this removal.
        var source = Crlf("""
            namespace TestProj;

            public interface IGreeter
            {
                string Greet();
            }

            public class Greeter : IGreeter
            {
                public string Greet() => "hello";
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "Greeter", memberName: "Greet", autoStage: true));
        Assert.That(result.IsError, Is.True, "Removing an interface's sole implementation still breaks compilation - compile validation must refuse it.");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed), "The refusal must come from compile validation.");
        Assert.That(result.ErrorData!.Detail, Does.Contain("CS0535"), "The compiler diagnostic CS0535 (does not implement interface member) must be carried in .Detail.");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public string Greet()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_InterfaceMemberWithImplementation_WithContainer_IsRefusedByPrecheck()
    {
        // Greeter.Greet would stay behind as an ordinary method, so this removal compiles: the precheck is the only guard,
        // which the skipPrecheck call below shows.
        var source = Crlf("""
            namespace TestProj;

            public interface IGreeter
            {
                string Greet();
            }

            public class Greeter : IGreeter
            {
                public string Greet() => "hello";
            }
            """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var refused = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "IGreeter", memberName: "Greet", autoStage: true));
        Assert.That(refused.IsError, Is.True, "An implemented interface member must be caught by the default precheck.");
        Assert.That(refused.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible), "The refusal must come from the tool-level precheck.");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("string Greet();"));

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "IGreeter", memberName: "Greet", skipPrecheck: true, autoStage: true));
        Assert.That(result.IsError, Is.False, "Without the precheck the removal compiles and applies, so nothing else guards this case.");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Not.Contain("string Greet();"));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public string Greet()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnNamespaceLevelRecord_ReferencedRecord_RefusedBySafeDeleteWithoutSkipPrecheck()
    {
        // Regression test for blocking_error_member_remove_skipprecheck_targetnotfound_ambiguous_symbol.md.
        // MemberTool(remove) routes type-level declarations to StructuralRefinementEngine.SafeDeleteSymbolAsync, and the
        // member-oriented tool-level precheck (callers/implementations) is skipped for types, so a record with a real
        // caller is refused by SafeDeleteSymbolAsync's own usage check with no skipPrecheck needed (or advertised).
        using var workspace = InMemoryWorkspace.Create(
            ("Chain.cs", Crlf("""
                namespace TestProj;

                public record CircularDependencyChain(string Name);
                """)),
            ("Caller.cs", Crlf("""
                namespace TestProj;

                public class Caller
                {
                    public CircularDependencyChain Make() => new CircularDependencyChain("x");
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var refused = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Chain.cs"), operation: MemberAction.remove, memberName: "CircularDependencyChain", autoStage: true));
        Assert.That(refused.IsError, Is.True, "A record with a real caller must be refused.");
        Assert.That(refused.ErrorData!.Message, Does.Contain("usages").Or.Contain("cannot be safely deleted"), "The refusal must come from SafeDeleteSymbolAsync's usage check, not a generic 'Member not found' or the member precheck.");
        Assert.That(refused.ErrorData!.Message, Does.Not.Contain("skipPrecheck"), "A type removal refusal must not advertise skipPrecheck.");
        Assert.That(workspace.ReadText("Chain.cs"), Does.Contain("record CircularDependencyChain"));

        // skipPrecheck: true gives the same engine refusal (it never bypassed SafeDeleteSymbolAsync).
        var skipPrecheck = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Chain.cs"), operation: MemberAction.remove, memberName: "CircularDependencyChain", skipPrecheck: true, autoStage: true));
        Assert.That(skipPrecheck.IsError, Is.True, "Member(remove) with skipPrecheck must still refuse a referenced type declaration.");
        Assert.That(skipPrecheck.ErrorData!.Message, Does.Contain("usages").Or.Contain("cannot be safely deleted"));
        Assert.That(workspace.ReadText("Chain.cs"), Does.Contain("record CircularDependencyChain"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnClassReferencedOnlyFromStringLiterals_RemovesAndWarnsWithLocations()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Legacy.cs", Crlf("""
                namespace TestProj;

                public class Legacy
                {
                }
                """)),
            ("Loader.cs", Crlf("""
                namespace TestProj;

                public static class Loader
                {
                    public static string A() => "Legacy";
                    public static string B() => "Legacy";
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Legacy.cs"), operation: MemberAction.remove, memberName: "Legacy", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Not.Contain("class Legacy"), "A type referenced only from string literals is removed (warn, not block).");
        Assert.That(((AppliedChangeSummary)result.SuccessData!).Description, Does.Contain("Loader.cs:5").And.Contain("Loader.cs:6"), "The warning names each matching literal as file:line.");
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result.SuccessData), Does.Contain("Loader.cs:5"), "The success message carries the warning too, for a caller that reads only the message.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnSelfReferencingClass_RemovesWithoutSkipPrecheck()
    {
        // Every reference to Node sits inside its own declaration, so the tool-level member precheck must not count them.
        using var workspace = InMemoryWorkspace.Create(
            ("Node.cs", Crlf("""
                namespace TestProj;

                public class Node
                {
                    public Node Next;

                    public int Depth() => Next == null ? 1 : 1 + Next.Depth();

                    public static Node Make() => new Node();
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Node.cs"), operation: MemberAction.remove, memberName: "Node", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Not.Contain("class Node"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnClassDeclaringItsOwnConstructor_IsAmbiguous()
    {
        // The type's own name matches the type and its same-named constructor; without preferredTarget neither is picked.
        using var workspace = InMemoryWorkspace.Create(
            ("Foo.cs", Crlf("""
                namespace TestProj;

                public class Foo
                {
                    public Foo() { }

                    public int X;
                }

                public class Other
                {
                    public int Y;
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var before = AllText(workspace);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: MemberAction.remove, memberName: "Foo", autoStage: true));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(AllText(workspace), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveMember_OnConstructorWithContainerNameOfItsType_RemovesOnlyTheConstructor()
    {
        // With containerName naming the type, the same-named constructor stays reachable and is the target.
        using var workspace = InMemoryWorkspace.Create(
            ("Foo.cs", Crlf("""
                namespace TestProj;

                public class Foo
                {
                    public Foo() { }

                    public int X;
                }

                public class Other
                {
                    public int Y;
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Foo.cs"), operation: MemberAction.remove, memberName: "Foo", containerName: "Foo", autoStage: true));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Contain("class Foo"));
        Assert.That(AllText(workspace), Does.Contain("class Other"));
        Assert.That(AllText(workspace), Does.Not.Contain("public Foo()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task DeleteUnusedSymbol_OnClassReferencedOnlyFromStringLiteral_DeletesAndWarnsWithLocation()
    {
        // Same engine as Member(remove) for a type, so the string-literal warning must surface here as well.
        using var workspace = InMemoryWorkspace.Create(
            ("Legacy.cs", Crlf("""
                namespace TestProj;

                public class Legacy
                {
                }
                """)),
            ("Loader.cs", Crlf("""
                namespace TestProj;

                public static class Loader
                {
                    public static string A() => "Legacy";
                }
                """)));
        var workspaceTools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => workspaceTools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("Legacy.cs"), symbolName: "Legacy"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(AllText(workspace), Does.Not.Contain("class Legacy"));
        var warnings = ((AppliedChangeSummary)result.SuccessData!).OtherData!.Where(item => item.Source == OtherDataItem.Sources.DeleteUnusedSymbol).ToList();
        Assert.That(warnings, Is.Not.Empty, "the string-literal reference must surface as a DeleteUnusedSymbol payload item");
        Assert.That(string.Join("\n", warnings.Select(item => item.Message)), Does.Contain("Loader.cs:5"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task DeleteUnusedSymbol_OnNamespacePosition_IsRefusedAsTargetIneligible()
    {
        // Line 1, column 11 is the namespace name: it resolves to the namespace symbol, which must never be deleted.
        using var workspace = InMemoryWorkspace.Create(("Legacy.cs", Crlf("""
                namespace TestProj;

                public class Legacy
                {
                }
                """)));
        var workspaceTools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);
        var before = workspace.ReadText("Legacy.cs");

        var result = await TestCall.Run(() => workspaceTools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("Legacy.cs"), projectName: "", docCommentId: "", line: 1, column: 11));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData!.Message, Does.Contain("namespace"));
        Assert.That(workspace.ReadText("Legacy.cs"), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnNamespaceName_IsNotDeletedAsAType()
    {
        using var workspace = InMemoryWorkspace.Create(("Legacy.cs", Crlf("""
                namespace TestProj;

                public class Legacy
                {
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var before = workspace.ReadText("Legacy.cs");

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Legacy.cs"), operation: MemberAction.remove, memberName: "TestProj", autoStage: true));

        Assert.That(result.IsError, Is.True);
        Assert.That(workspace.ReadText("Legacy.cs"), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnUnreferencedRecord_RemovesRecord()
    {
        // Regression test for docs/current/blockers/blocking_error_member_remove_refuses_record_types.md.
        // MemberTool(remove) routes type-level declarations to StructuralRefinementEngine.SafeDeleteSymbolAsync,
        // so an unreferenced record is removed rather than refused.
        using var workspace = InMemoryWorkspace.Create(
            ("Orphan.cs", Crlf("""
                namespace TestProj;

                public record OrphanRecord(string Name);
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Orphan.cs"), operation: MemberAction.remove, memberName: "OrphanRecord", autoStage: true));
        Assert.That(result.IsError, Is.False, "Member(remove) must remove an unreferenced type-level declaration.");
        Assert.That(AllText(workspace), Does.Not.Contain("OrphanRecord"), "The resulting solution text must no longer contain the record.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OnUnreferencedInterface_RemovesInterface()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("IOrphan.cs", Crlf("""
                namespace TestProj;

                public interface IOrphan { void M(); }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("IOrphan.cs"), operation: MemberAction.remove, memberName: "IOrphan", autoStage: true));
        Assert.That(result.IsError, Is.False, "Member(remove) must remove an unreferenced interface declaration.");
        Assert.That(AllText(workspace), Does.Not.Contain("IOrphan"), "The resulting solution text must no longer contain the interface.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OverrideWithNoCallersOrImplementations_SucceedsByDefault()
    {
        // An override with no callers of its own and nothing further overriding it is flagged by neither the
        // tool-level precheck nor the engine's caller check, so the precheck is not over-broad.
        using var workspace = InMemoryWorkspace.Create(
            ("AnimalBase.cs", Crlf("""
                namespace TestProj;

                public class AnimalBase
                {
                    public virtual string Speak() => "...";
                }
                """)),
            ("Dog.cs", Crlf("""
                namespace TestProj;

                public class Dog : AnimalBase
                {
                    public override string Speak() => "woof";
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Dog.cs"), operation: MemberAction.remove, memberName: "Speak", autoStage: true));
        Assert.That(result.IsError, Is.False, "An override with no callers and nothing overriding it in turn must succeed under the default precheck.");
        Assert.That(workspace.ReadText("Dog.cs"), Does.Not.Contain("Speak()"));
        Assert.That(workspace.ReadText("AnimalBase.cs"), Does.Contain("public virtual string Speak()"));
    }

    // Regression coverage for docs/current/blockers/blocking_error_member_replace_interface_notfound.md:
    // replace/remove must be able to target an interface's own property declaration (excludeInterfaceMembers: false).
    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_InterfaceProperty_NoImplementerInFile_Succeeds()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("IGreeter.cs", Crlf("""
                namespace TestProj;

                public interface IGreeter
                {
                    string Greeting { get; }
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("IGreeter.cs"), operation: MemberAction.remove, memberName: "Greeting", autoStage: true));
        Assert.That(result.IsError, Is.False, "Member(remove) must be able to target a property declared directly on an interface.");
        Assert.That(workspace.ReadText("IGreeter.cs"), Does.Not.Contain("Greeting"));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_UnreferencedMethod_ReportsVerifiedRemovalAndKeepsSibling()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Greeter.cs", Crlf("""
                namespace TestProj;

                public class Greeter
                {
                    public string Hello() => "hello";
                    public string Goodbye() => "bye";
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, memberName: "Hello", autoStage: true));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Contain("Verified"), "A successful non-dry-run removal must report that the repeat lookup found no declaration.");
        Assert.That(summary.Description, Does.Contain("'Hello'"), "The message must name the removed method.");
        var text = workspace.ReadText("Greeter.cs");
        Assert.That(text, Does.Not.Contain("Hello()"), "The removed method must no longer be in the file text.");
        Assert.That(text, Does.Contain("Goodbye()"), "The sibling method must still be in the file text.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OverloadSelectedByContextSnippet_RemovesOnlyThatOverload()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Printer.cs", Crlf("""
                namespace TestProj;

                public class Printer
                {
                    public void Print(string text) { }
                    public void Print(int number) { }
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Printer.cs"), operation: MemberAction.remove, memberName: "Print", contextSnippet: "public void Print(int number)", autoStage: true));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.Description, Does.Contain("'Print'"), "The message must name the removed member.");
        Assert.That(summary.Description, Does.Contain("Verified"), "The snippet no longer matches after removal, so the repeat lookup must find no declaration.");
        var text = workspace.ReadText("Printer.cs");
        Assert.That(text, Does.Not.Contain("Print(int number)"), "The overload selected by the snippet must be removed.");
        Assert.That(text, Does.Contain("Print(string text)"), "The other overload must still be in the file text.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_DryRun_DoesNotClaimVerified()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Greeter.cs", Crlf("""
                namespace TestProj;

                public class Greeter
                {
                    public string Hello() => "hello";
                    public string Goodbye() => "bye";
                }
                """)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var before = AllText(workspace);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, memberName: "Hello", dryRun: true, autoStage: true));
        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = (AppliedChangeSummary)result.SuccessData!;
        Assert.That(summary.DryRun, Is.True);
        Assert.That(summary.Description, Does.Not.Contain("Verified"), "A dry run writes nothing, so it must not claim the removal was verified.");
        Assert.That(summary.Description, Is.EqualTo("Removed 'Hello' from Greeter.cs."));
        Assert.That(AllText(workspace), Is.EqualTo(before), "A dry run must leave every document text unchanged.");
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OverloadsNoSnippet_ReturnsAmbiguityError_AndLeavesFileUnchanged()
    {
        var source = """
            namespace TestProj;

            public class Helper
            {
                public void Do(int x) { }
                public void Do(string s) { }

                public void UseIt()
                {
                    Do("a");
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var before = workspace.ReadText("Helper.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "Do", autoStage: true));
        Assert.That(result.IsError, Is.True, "Overloaded Do without contextSnippet must not be removed.");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("Ambiguous"));
        Assert.That(workspace.ReadText("Helper.cs"), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringStructuralTools")] // sentinel:auto-category
    public async Task RemoveMember_OverloadsNoSnippet_SkipPrecheckTrue_ReturnsAmbiguityError_AndLeavesFileUnchanged()
    {
        var source = """
            namespace TestProj;

            public class Helper
            {
                public void Do(int x) { }
                public void Do(string s) { }

                public void UseIt()
                {
                    Do("a");
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create(("Helper.cs", source));
        var before = workspace.ReadText("Helper.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Helper.cs"), operation: MemberAction.remove, memberName: "Do", skipPrecheck: true, autoStage: true));
        Assert.That(result.IsError, Is.True, "Overloaded Do without contextSnippet must not be removed even with skipPrecheck: true.");
        Assert.That(result.ErrorData, Is.Not.Null);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("Ambiguous"));
        Assert.That(workspace.ReadText("Helper.cs"), Is.EqualTo(before));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_InterfaceMember_UsedOnlyThroughImplementer_Succeeds()
    {
        var source = Crlf("""
        namespace TestProj;

        public interface IGreeter
        {
            string Greet();
        }

        public class Greeter : IGreeter
        {
            public string Greet() => "hello";
        }

        public class Caller
        {
            public string Call() => new Greeter().Greet();
        }
        """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "IGreeter", memberName: "Greet", skipPrecheck: true, autoStage: true));

        // IsError False also covers the compile check the write goes through.
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Not.Contain("string Greet();"));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public string Greet()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task RemoveSet_InterfaceMember_UsedOnlyThroughImplementer_Succeeds()
    {
        var source = Crlf("""
        namespace TestProj;

        public interface IGreeter
        {
            string Greet();

            string Wave();
        }

        public class Greeter : IGreeter
        {
            public string Greet() => "hello";

            public string Wave() => "wave";
        }

        public class Caller
        {
            public string Call() => new Greeter().Greet() + new Greeter().Wave();
        }
        """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "IGreeter", memberNames: ["Greet", "Wave"], skipPrecheck: true, autoStage: true));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Not.Contain("string Greet();"));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Not.Contain("string Wave();"));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public string Greet()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_InterfaceMember_UsedThroughInterface_Refused()
    {
        var source = Crlf("""
        namespace TestProj;

        public interface IGreeter
        {
            string Greet();
        }

        public class Greeter : IGreeter
        {
            public string Greet() => "hello";
        }

        public class Caller
        {
            public string Call(IGreeter greeter) => greeter.Greet();
        }
        """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "IGreeter", memberName: "Greet", skipPrecheck: true, autoStage: true));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("string Greet();"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_Override_CalledThroughBase_Refused()
    {
        var source = Crlf("""
        namespace TestProj;

        public class BaseGreeter
        {
            public virtual string Greet() => "base";
        }

        public class Greeter : BaseGreeter
        {
            public override string Greet() => "hello";
        }

        public class Caller
        {
            public string Call(BaseGreeter greeter) => greeter.Greet();
        }
        """);
        using var workspace = InMemoryWorkspace.Create(("Greeter.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.Member(reason: "test message", filePath: workspace.PathOf("Greeter.cs"), operation: MemberAction.remove, containerName: "Greeter", memberName: "Greet", skipPrecheck: true, autoStage: true));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Greeter.cs"), Does.Contain("public override string Greet()"));
    }
}
