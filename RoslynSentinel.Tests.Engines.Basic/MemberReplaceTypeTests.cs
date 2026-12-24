using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.MemberEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>Member(replace) with a whole class or record as newMemberSource.</summary>
[TestFixture]
[Category("MemberRefactoringEngine")]
public class MemberReplaceTypeTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private MemberEditEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestTools.ToolContainer(_workspaceManager).GetRequiredService<MemberEditEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Test.cs", source)]));

    private const string ClassSource = """
        public class Box
        {
            private int _count;

            public Box() { }

            public int Size { get; set; }

            public void Add(int value) { _count += value; }

            public void Add(string value) { }

            public enum Color { Red, Green }
        }
        """;

    [Test]
    public async Task ReplaceClass_OmittingMembers_AppliesAndListsThem()
    {
        SetSource(ClassSource);

        var result = await _engine.ReplaceMemberAsync("Test.cs", "Box", """
            public class Box
            {
                private int _count;

                public int Size { get; set; }

                public void Add(int value) { _count += value; }

                public enum Color { Red }
            }
            """);

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.DroppedMembers, Is.EqualTo(new[] { "constructor Box()", "method Add(string)", "enum value Color.Green" }));
        Assert.That(result.UpdatedText, Does.Not.Contain("Add(string value)").And.Not.Contain("Green"));
    }

    [Test]
    public async Task ReplaceClass_KeepingEveryMember_ListsNone()
    {
        SetSource(ClassSource);

        var result = await _engine.ReplaceMemberAsync("Test.cs", "Box", ClassSource.Replace("_count += value;", "_count -= value;"));

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.DroppedMembers, Is.Null);
    }

    [Test]
    public async Task ReplaceRecord_OmittingAPositionalParameterAndAMethod_ListsBoth()
    {
        SetSource("public record Person(string Name, int Age)\n{\n    public string Greet() => Name;\n}\n");

        var result = await _engine.ReplaceMemberAsync("Test.cs", "Person", "public record Person(string Name);");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.DroppedMembers, Is.EqualTo(new[] { "property Age", "method Greet()" }));
    }

    [Test]
    public async Task ReplaceRecord_PositionalParameterMovedToAProperty_ListsNone()
    {
        SetSource("public record Person(string Name);\n");

        var result = await _engine.ReplaceMemberAsync("Test.cs", "Person", "public record Person\n{\n    public string Name { get; init; } = \"\";\n}");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.DroppedMembers, Is.Null);
    }

    [Test]
    public async Task ReplacePartialClass_ComparesOnlyTheReplacedPart()
    {
        SetSource("public partial class Split\n{\n    public void Here() { }\n}\n\npublic class Other { }\n");
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var project = solution.Projects.Single();
        _workspaceManager.SetTestSolution(project.AddDocument("Second.cs", "public partial class Split\n{\n    public void There() { }\n}\n", filePath: "Second.cs").Project.Solution);

        var result = await _engine.ReplaceMemberAsync("Test.cs", "Split", "public partial class Split\n{\n    public void Here() { }\n}");

        Assert.That(result.DroppedMembers, Is.Null);
    }

    [TestCase("public class Renamed { }")]
    [TestCase("public class Box { }\npublic class Extra { }")]
    [TestCase("public class Box { }\npublic void Loose() { }")]
    public async Task ReplaceClass_DifferentNameOrExtraDeclarations_IsInvalidArgument(string newSource)
    {
        SetSource(ClassSource);

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(() => _engine.ReplaceMemberWithAdditionsAsync("Test.cs", "Box", newSource));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase("public record Box { }", "public class Box { }")]
    [TestCase("public struct Box { }", "public struct Box { }")]
    [TestCase("public interface Box { }", "public interface Box { }")]
    [TestCase("public enum Box { One }", "public enum Box { Two }")]
    [TestCase("public struct Box { }", "public class Box { }")]
    public async Task ReplaceType_OtherKind_IsTargetIneligible(string oldSource, string newSource)
    {
        SetSource(oldSource);

        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(() => _engine.ReplaceMemberAsync("Test.cs", "Box", newSource));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }
}
