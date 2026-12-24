using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (InMemoryWorkspace) refusal tests for MoveMemberTool, split out of BatteryTwentyFourTests so they cannot
// leak files into the bin dir. Each refusal must leave every document text unchanged.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberRefusalTests
{

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_FieldMapValueNotTargetField_ReturnsInvalidArgument()
    {
        var source = "public class Source\n{\n    private int _a;\n    public int Get() => _a;\n}\n\npublic class Target\n{\n    private int _b;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", source));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", fieldMap: new Dictionary<string, string> { ["_a"] = "_nope" }));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(source), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepAsDeprecatedWrapper_ToBaseClass_ReturnsTargetIneligible()
    {
        var original = "public class Base\n{\n}\n\npublic class Source : Base\n{\n    public int Get() => 1;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Base", oldMember: MoveMemberOldMember.keepAsDeprecatedWrapper));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Facts.OfType<RetryInputsHint>().Single().Set["oldMember"], Is.EqualTo(nameof(MoveMemberOldMember.remove)));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_ForwarderReceiver_WithRemove_ReturnsInvalidArgument()
    {
        var original = "public class Source\n{\n    private Target _impl = new Target();\n    public int Get() => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", forwarderReceiver: "_impl"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Facts.OfType<RetryInputsHint>().Single().Remove, Is.EqualTo(new[] { "forwarderReceiver" }));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_PartialSourceClass_ReturnsTargetIneligible()
    {
        var original = "public partial class Source\n{\n    public int Get() => 1;\n}\n\npublic partial class Source\n{\n    public int Other() => 2;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_PartialClassSplitAcrossFiles_RequestedMemberInOtherPart_MovesItWithThatPartAsSource()
    {
        var sourceA = "public partial class Source\n{\n    public int Get() => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        var sourceB = "public partial class Source\n{\n    public static int Other() => 2;\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceA), ("SourceOther.cs", sourceB));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Source.cs"), sourceClassName: "Source", memberNames: ["Other"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False);
        Assert.That(workspace.ReadText("Source.cs"), Does.Contain("public static int Other() => 2;"), "Other lands in Target, which is in Source.cs");
        Assert.That(workspace.ReadText("Source.cs"), Does.Contain("public int Get() => 1;"), "Get is untouched");
        Assert.That(workspace.ReadText("SourceOther.cs"), Does.Not.Contain("Other()"), "Other must leave the part it was declared in");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_ExtensionMethod_ReturnsTargetIneligible()
    {
        var original = "public static class Source\n{\n    public static int Get(this string s) => 1;\n}\n\npublic static class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("extension method"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_PrivateMethodWithStayingUser_ReturnsTargetIneligible()
    {
        var original = "public class Source\n{\n    private int Get() => 1;\n\n    public int Use() => Get();\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("CS0122"));
        Assert.That(result.ErrorData?.Facts.OfType<AccessibilityChangeHint>().Single().Name, Is.EqualTo("Get"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepAsDeprecatedWrapper_ProtectedMethod_ReturnsTargetIneligible()
    {
        var original = "public class Source\n{\n    protected int Get() => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepAsDeprecatedWrapper));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("CS0122"));
        Assert.That(result.ErrorData?.Facts.OfType<AccessibilityChangeHint>().Single().Name, Is.EqualTo("Get"));
        Assert.That(result.ErrorData?.Facts.OfType<RetryInputsHint>().Single().Set["oldMember"], Is.EqualTo(nameof(MoveMemberOldMember.remove)));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_MethodUsingClassTypeParameter_ReturnsTargetIneligible()
    {
        var original = "public class Source<T>\n{\n    public T Echo(T value) => value;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Echo"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("type parameter 'T'"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_GenericClass_MethodNotUsingTypeParameter_NotRefusedForTypeParameter()
    {
        var original = "public class Source<T>\n{\n    public static int One() => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["One"], targetClassName: "Target"));
        Assert.That(result.ErrorData?.Message ?? string.Empty, Does.Not.Contain("type parameter"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepAsDeprecatedWrapper_ExtensionMethod_ReturnsTargetIneligible()
    {
        var original = "public static class Source\n{\n    public static int Get(this string s) => 1;\n}\n\npublic static class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepAsDeprecatedWrapper));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData?.Message, Does.Contain("extension method"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_Property_ReturnsTargetIneligible()
    {
        var original = "public class Source\n{\n    public int Value => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Value"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_OverrideMethod_ReturnsTargetIneligible()
    {
        var original = "public class Base\n{\n    public virtual int Get() => 1;\n}\n\npublic class Source : Base\n{\n    public override int Get() => 2;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_AbstractMethod_ReturnsTargetIneligible()
    {
        var original = "public abstract class Source\n{\n    public abstract int Get();\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_VirtualMethod_ReturnsTargetIneligible()
    {
        var original = "public class Source\n{\n    public virtual int Get() => 1;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Get"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_KeepDelegator_InstanceTwoCandidateFields_NoForwarderReceiver_ReturnsInvalidArgument()
    {
        var original = "public class Source\n{\n    private readonly Target _a = new Target();\n    private readonly Target _b = new Target();\n    public int Foo(int x) { return x + 1; }\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Foo"], targetClassName: "Target", oldMember: MoveMemberOldMember.keepDelegator));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Facts.OfType<RetryInputsHint>().Select(r => r.Set["forwarderReceiver"]), Is.EquivalentTo(new[] { "_a", "_b" }), "One ready retry per candidate field.");
        Assert.That(result.ErrorData?.Message, Does.Contain("_a").And.Contain("_b"), "The refusal must list both candidate fields.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused keep-mode move must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_SomeRequestedNamesMissing_ReturnsNotFoundAndWritesNothing()
    {
        var before = "public class Source\n{\n    public int Foo() => 1;\n    public int Bar() => 2;\n}\n\npublic class Target\n{\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", before));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Foo", "Missing"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("Missing"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(before), "A refused move must not write anything.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_StrandedOverloadFallbackWithNoReceiver_RefusalOffersKeepAsDeprecatedWrapperCall()
    {
        // Save(int) moves, Save(long) stays, and Caller has no Target receiver: `a.Save(1)` would silently bind to Save(long).
        var original = "public class Source\n{\n    public int Save(int a) => 1;\n    public int Save(long a) => 2;\n}\n\npublic class Target\n{\n}\n\npublic class Caller\n{\n    private readonly Source a = new Source();\n\n    public int Run()\n    {\n        return a.Save(1);\n    }\n}\n".ReplaceLineEndings("\r\n");
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(int)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Facts.OfType<RetryInputsHint>().Where(r => r.Set.ContainsKey("oldMember")).Select(r => r.Set["oldMember"]), Is.EqualTo(new[] { nameof(MoveMemberOldMember.keepAsDeprecatedWrapper) }), "The refusal carries the keep-mode alternative.");
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }
}
