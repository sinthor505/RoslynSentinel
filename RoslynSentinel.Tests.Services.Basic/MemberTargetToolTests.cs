using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) Member(replace) tests for the container rules: a named container must hold the
// declaration, no implementation-over-interface preference, and no crossing between an enum member and a class member.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberTargetToolTests
{
    private const string FileName = "Target.cs";

    private static readonly string InterfaceAndImplementation = Crlf("""
        namespace TestProj;

        public interface IRunner
        {
            void Run();
        }

        public class Runner : IRunner
        {
            public void Run() { }
        }
        """);

    private static readonly string EnumAndClass = Crlf("""
        namespace TestProj;

        public enum Mode { Name, Other }

        public class Holder
        {
            public void Name() { }
        }
        """);

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_WrongContainer_IsNotFoundAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, containerName: "Mode", memberName: "Run", newMemberSource: "public void Run(int x) { }", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.StructuredDetail, Is.Not.Null.And.Not.Empty);
        Assert.That(result.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_InterfaceAndImplementation_NoContainer_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, memberName: "Run", newMemberSource: "public void Run(int x) { }", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.StructuredDetail, Is.Not.Null);
        Assert.That(result.StructuredDetail!.Count, Is.EqualTo(2));
        Assert.That(result.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_ContainerNamesTheInterface_EditsTheInterfaceMember()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, InterfaceAndImplementation));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, containerName: "IRunner", memberName: "Run", newMemberSource: "[System.Obsolete(\"Edited\")] void Run();", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        var text = workspace.ReadText(FileName);
        Assert.That(text, Does.Contain("[System.Obsolete(\"Edited\")]"));
        Assert.That(text.IndexOf("Edited", StringComparison.Ordinal), Is.LessThan(text.IndexOf("class Runner", StringComparison.Ordinal)), "The edit is in the interface.");
        Assert.That(text, Does.Contain("public void Run() { }"), "The implementation is left alone.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_EnumAndClassMemberSameName_NoContainer_IsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, EnumAndClass));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, memberName: "Name", newMemberSource: "public void Name(int x) { }", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.StructuredDetail, Is.Not.Null);
        Assert.That(result.StructuredDetail!.Count, Is.EqualTo(2));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(EnumAndClass));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_ClassContainer_LeavesTheEnumMember()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, EnumAndClass));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, containerName: "Holder", memberName: "Name", newMemberSource: "public void Name(int x) { }", autoStage: true);
        Assert.That(ServiceError.IsError(result), Is.False);
        var text = workspace.ReadText(FileName);
        Assert.That(text, Does.Contain("public void Name(int x) { }"));
        Assert.That(text, Does.Contain("public enum Mode { Name, Other }"));
    }

    private static readonly string SingleTargetWithNeighbour = Crlf("""
        namespace TestProj;

        public class Worker
        {
            public int Target()
            {
                return 1;
            }

            public int Neighbour()
            {
                var marker = 2;
                return marker;
            }
        }
        """);

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_SingleCandidate_SnippetMatchesNothing_IsNotFoundAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, SingleTargetWithNeighbour));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, memberName: "Target", newMemberSource: "public int Target() { return 5; }", contextSnippet: "THIS_SNIPPET_DOES_NOT_EXIST_IN_FILE", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        // The typed detail of a snippet miss: one SnippetFailureDetail with the NoMatch outcome (the member's own candidate rows may also be listed).
        Assert.That(result.StructuredDetail, Is.Not.Null.And.Not.Empty);
        var snippetDetail = result.StructuredDetail!.OfType<RoslynSentinel.Common.Snippets.SnippetFailureDetail>().Single();
        Assert.That(snippetDetail.Outcome, Is.EqualTo("NoMatch"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(SingleTargetWithNeighbour));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Replace_SingleCandidate_SnippetElsewhereInFile_IsAmbiguousWithCandidates()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, SingleTargetWithNeighbour));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.replace, memberName: "Target", newMemberSource: "public int Target() { return 5; }", contextSnippet: "var marker = 2;", autoStage: true));
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.StructuredDetail, Is.Not.Null.And.Not.Empty);
        Assert.That(result.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(SingleTargetWithNeighbour));
    }

    private static readonly string TypeAndConstructor = Crlf("""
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
        """);

    private static readonly string EnumBesideCtorlessClass = Crlf("""
        namespace TestProj;

        public enum Kind { Circle }

        public class Circle
        {
            public int R;
        }
        """);

    private static readonly string EnumBesideClassWithConstructor = Crlf("""
        namespace TestProj;

        public enum Kind { Circle }

        public class Circle
        {
            public Circle() { }
        }
        """);

    private static readonly string RecordWithConstructor = Crlf("""
        namespace TestProj;

        public record Pt(int X)
        {
            public Pt() : this(0) { }
        }
        """);

    private static async Task<(ResultError? Error, string After)> RemoveAsync(string source, string memberName, string? containerName = null, string? contextSnippet = null, PreferredTarget? preferredTarget = null, bool skipPrecheck = false)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager);
        object? payload = null;
        var result = await ServiceError.CaptureAsync(async () => payload = await tools.Member(reason: "test message", filePath: workspace.PathOf(FileName), operation: MemberAction.remove, containerName: containerName, memberName: memberName, contextSnippet: contextSnippet, skipPrecheck: skipPrecheck, preferredTarget: preferredTarget, autoStage: true));
        if (result is null)
        {
            Assert.That(ServiceError.IsError(payload), Is.False);
        }

        return (result, workspace.ReadText(FileName));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_WrongContainer_IsNotFoundAndWritesNothing()
    {
        var (result, after) = await RemoveAsync(InterfaceAndImplementation, "Run", containerName: "Mode");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.StructuredDetail, Is.Not.Null.And.Not.Empty);
        Assert.That(result.StructuredDetail!.All(d => d is AmbiguousCandidate), Is.True);
        Assert.That(after, Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_WrongContainer_SkipPrecheck_IsNotFound()
    {
        var (result, after) = await RemoveAsync(InterfaceAndImplementation, "Run", containerName: "Mode", skipPrecheck: true);
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(after, Is.EqualTo(InterfaceAndImplementation));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_TopLevelTypeWithNamespaceContainer_DeletesIt()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo", containerName: "TestProj");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Foo"));
        Assert.That(after, Does.Contain("class Other"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_TypeAndOwnConstructor_IsAmbiguousWithBoth()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var kinds = result.StructuredDetail!.OfType<AmbiguousCandidate>().Select(c => c.Kind).ToList();
        Assert.That(kinds, Is.EquivalentTo(new[] { "constructor", "class" }));
        Assert.That(after, Is.EqualTo(TypeAndConstructor));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_TypeContainer_RemovesTheConstructor()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo", containerName: "Foo");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Contain("class Foo"));
        Assert.That(after, Does.Not.Contain("public Foo()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_SnippetOnClassLine_RemovesTheType()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo", contextSnippet: "public class Foo");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Foo"));
        Assert.That(after, Does.Contain("class Other"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_PreferredTargetClass_RemovesTheType()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo", preferredTarget: PreferredTarget.@class);
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Foo"));
        Assert.That(after, Does.Contain("class Other"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_PreferredTargetConstructor_RemovesTheConstructor()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Foo", preferredTarget: PreferredTarget.constructor);
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Contain("class Foo"));
        Assert.That(after, Does.Not.Contain("public Foo()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_EnumAndClassMemberSameName_SnippetOnEnumLine_RemovesTheEnumMember()
    {
        // The enum member's own line: a snippet selects it only when it starts inside the member's span.
        var source = Crlf("""
            namespace TestProj;

            public enum Mode
            {
                Name,
                Other
            }

            public class Holder
            {
                public void Name() { }
            }
            """);
        var (result, after) = await RemoveAsync(source, "Name", contextSnippet: "Name,");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        var enumPart = after[..after.IndexOf("class Holder", StringComparison.Ordinal)];
        Assert.That(enumPart, Does.Not.Contain("Name"), "The enum member is gone.");
        Assert.That(after, Does.Contain("public void Name() { }"), "The class member is left alone.");
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_EnumMemberBesideSameNamedClass_SnippetOnClassLine_RemovesTheClass()
    {
        var (result, after) = await RemoveAsync(EnumBesideCtorlessClass, "Circle", contextSnippet: "public class Circle");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Circle"));
        Assert.That(after, Does.Contain("enum Kind { Circle }"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_RecordConstructor_PreferredTargetConstructor_RemovesTheConstructor()
    {
        var (result, after) = await RemoveAsync(RecordWithConstructor, "Pt", preferredTarget: PreferredTarget.constructor);
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Contain("record Pt(int X)"));
        Assert.That(after, Does.Not.Contain(": this(0)"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_ContainerNamesCtorlessType_RemovesTheType()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Other", containerName: "Other");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Other"));
        Assert.That(after, Does.Contain("class Foo"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_EnumMemberBesideClassWithConstructor_SnippetOnClassLine_RemovesTheClass()
    {
        var (result, after) = await RemoveAsync(EnumBesideClassWithConstructor, "Circle", contextSnippet: "public class Circle");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("class Circle"));
        Assert.That(after, Does.Contain("enum Kind { Circle }"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_PreferredTargetConstructor_NoDeclaredConstructor_IsNotFound()
    {
        var (result, after) = await RemoveAsync(TypeAndConstructor, "Other", preferredTarget: PreferredTarget.constructor);
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(after, Is.EqualTo(TypeAndConstructor));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_SameNameCallerOnSiblingTypeDeclaredFirst_WithContainer_IsNotRefused()
    {
        var source = Crlf("""
            namespace TestProj;

            public class B
            {
                public void Foo(int x) { }

                public void Use()
                {
                    Foo(1);
                }
            }

            public class A
            {
                public void Foo(int x) { }
            }
            """);
        var (result, after) = await RemoveAsync(source, "Foo", containerName: "A");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Contain("Foo(1);"));
        Assert.That(after.Split("void Foo(int x)").Length - 1, Is.EqualTo(1));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_SameNameImplementationOnSiblingTypeDeclaredFirst_WithContainer_IsNotRefused()
    {
        var source = Crlf("""
            namespace TestProj;

            public class B
            {
                public virtual void Foo() { }
            }

            public class C : B
            {
                public override void Foo() { }
            }

            public class A
            {
                public virtual void Foo() { }
            }
            """);
        var (result, after) = await RemoveAsync(source, "Foo", containerName: "A");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after.Split("void Foo()").Length - 1, Is.EqualTo(2));
        Assert.That(after, Does.Contain("public override void Foo()"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_CallerOnTargetType_WithContainer_IsStillRefused()
    {
        var source = Crlf("""
            namespace TestProj;

            public class A
            {
                public void Foo(int x) { }

                public void Use()
                {
                    Foo(1);
                }
            }
            """);
        var (result, after) = await RemoveAsync(source, "Foo", containerName: "A");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(after, Is.EqualTo(source));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_OneOfTwoVariables_SiblingUsed_IsRefused()
    {
        var source = Crlf("""
            namespace TestProj;

            public class Counter
            {
                private int _a, _b;

                public int Read() => _b;
            }
            """);
        var (result, after) = await RemoveAsync(source, "_a", containerName: "Counter");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(after, Is.EqualTo(source));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_EventField_PrecheckResolves()
    {
        var source = Crlf("""
            using System;

            namespace TestProj;

            public class Notifier
            {
                public event EventHandler Changed;
            }
            """);
        var (result, after) = await RemoveAsync(source, "Changed");
        Assert.That(result, Is.Null);
        Assert.That(after, Does.Not.Contain("Changed"));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_EventFieldSubscribed_IsRefused()
    {
        var source = Crlf("""
            using System;

            namespace TestProj;

            public class Notifier
            {
                public event EventHandler Changed;

                public void Subscribe()
                {
                    Changed += OnChanged;
                }

                private void OnChanged(object sender, EventArgs e) { }
            }
            """);
        var (result, after) = await RemoveAsync(source, "Changed", containerName: "Notifier");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(after, Is.EqualTo(source));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_UsedEnumMemberBesideASameNamedClass_IsRefusedByTheCallerCheck()
    {
        var source = Crlf("""
        namespace TestProj;

        public enum Mode
        {
            Name,
            Other
        }

        public class Name { }

        public class Holder
        {
            public Mode Current = Mode.Name;
        }
        """);
        var (result, after) = await RemoveAsync(source, "Name", contextSnippet: "Name,");
        Assert.That(result, Is.Not.Null, "the call must be refused");
        Assert.That(result!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(after, Is.EqualTo(source));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public async Task Remove_SnippetPicksAShadowedLocalFunction_RemovesTheLocalFunction()
    {
        var source = Crlf("""
        namespace TestProj;

        public class Holder
        {
            public void Helper() { }

            public void Run()
            {
                void Helper(int x) { }
            }
        }
        """);
        var (result, after) = await RemoveAsync(source, "Helper", contextSnippet: "void Helper(int x)");
        Assert.That(result, Is.Null, $"error: {result?.ErrorCode}");
        Assert.That(after, Does.Not.Contain("void Helper(int x)"), "The local function is gone.");
        Assert.That(after, Does.Contain("public void Helper() { }"), "The member is left alone.");
    }
}
