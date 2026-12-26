using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// MoveMember: a moved static member that reads a constant staying in the source class, the text of a newly created file, a same-file
// move between two namespaces, and Member replace keeping a plain comment above the member.
[TestFixture]
[Category("MemberRefactoringEngine")]
public class MoveMemberStayingStaticAndNewFileTests
{
    private const string Eol = "\r\n";

    [TestCase("public")]
    [TestCase("internal")]
    public async Task StaticMethodReadingStayingConstant_ToExistingClass_IsQualifiedAsync(string accessibility)
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public static class A", "{", $"    {accessibility} const string Tag = \"x\";", "",
                "    public static string Read() => Tag;", "}")),
            ("Target.cs", Lines("namespace Other;", "", "public static class B", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);

        var result = await MoveAsync(workspace, "Source.cs", "A", "Read", "B", workspace.PathOf("Target.cs"));

        Assert.That(TextOf(result, "Target.cs"), Does.Contain("=> Example.A.Tag;"));
    }

    [Test]
    public async Task StaticMethodReadingStayingPublicConstant_ToNewClass_IsQualifiedAndTheFileIsTidyAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("using System.Text;", "", "namespace Example;", "", "public static class A", "{", "    public const string Tag = \"x\";", "",
                "    public static string Read() => Tag;", "", "    public static int Size() => new StringBuilder().Length;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);

        var result = await MoveAsync(workspace, "Source.cs", "A", "Read", "Helpers", null);

        var created = TextOf(result, "Helpers.cs");
        Assert.That(created, Does.Contain("=> A.Tag;"));
        Assert.That(created, Does.Not.Contain("using ").And.StartWith("namespace Example;"));
    }

    [Test]
    public async Task CreateStaticTarget_NewFileHasNoBlankLineBeforeTheClosingBraceAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class A", "{", "    public int Twice(int v) => v * 2;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var engine = Engine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "A", ["Twice"], "Helpers", null, CancellationToken.None, createStaticTarget: true);

        Assert.That(TextOf(result, "Helpers.cs"), Does.EndWith("v * 2;" + Eol + "}" + Eol));
    }

    [Test]
    public async Task StaticMethodReadingStayingProtectedConstant_IsRefusedAndTheNamedRetryWorksAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class A", "{", "    protected const string Tag = \"x\";", "",
                "    public static string Read() => Tag;", "}")),
            ("Target.cs", Lines("namespace Example;", "", "public static class B", "{", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);

        var error = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await MoveAsync(workspace, "Source.cs", "A", "Read", "B", workspace.PathOf("Target.cs")));
        var retry = error!.StructuredDetail!.OfType<MoveMemberCompanionRetry>().Single();
        Assert.That(retry.MemberNames, Is.EquivalentTo(new[] { "Read", "Tag" }));

        var result = await Engine(workspace).MoveMemberAsync(workspace.PathOf("Source.cs"), "A", retry.MemberNames.ToArray(), "B", workspace.PathOf("Target.cs"), CancellationToken.None);

        Assert.That(TextOf(result, "Target.cs"), Does.Contain("const string Tag"));
    }

    [Test]
    public async Task SameFileMoveToAnotherNamespace_AddsTheMissingUsingAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace First", "{", "    public class Item", "    {", "    }", "",
                "    public static class A", "    {", "        public static Item Make() => new Item();", "    }", "}", "",
                "namespace Second", "{", "    public static class B", "    {", "    }", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);

        var result = await MoveAsync(workspace, "Source.cs", "A", "Make", "B", workspace.PathOf("Source.cs"));

        Assert.That(TextOf(result, "Source.cs"), Does.StartWith("using First;" + Eol));
    }

    [TestCase("// Why this exists.\r\npublic int Get() => 2;")]
    [TestCase("// Why this exists.\r\n/// <summary>Gets.</summary>\r\npublic int Get() => 2;")]
    public async Task ReplaceMember_KeepsThePlainCommentGivenAboveTheMemberAsync(string newSource)
    {
        using var workspace = InMemoryWorkspace.Create(("Source.cs", Lines("namespace Example;", "", "public class A", "{",
            "    // Section.", "", "    // Old note.", "    public int Get() => 1;", "}")));
        var engine = Support.Basic.TestEngines.MemberEditEngine(workspace.Manager);

        var result = await engine.ReplaceMemberAsync(workspace.PathOf("Source.cs"), "Get", newSource);

        Assert.That(result.UpdatedText, Does.Contain("// Why this exists.").And.Contain("// Section.").And.Not.Contain("// Old note."));
    }

    private static MemberMoveEngine Engine(InMemoryWorkspace workspace) => Support.Basic.TestTools.ToolContainer(workspace.Manager).GetRequiredService<MemberMoveEngine>();

    private static Task<MoveMemberResult> MoveAsync(InMemoryWorkspace workspace, string sourceFile, string className, string member, string target, FilePathWrapper? targetFile)
        => Engine(workspace).MoveMemberAsync(workspace.PathOf(sourceFile), className, [member], target, targetFile, CancellationToken.None);

    private static string TextOf(MoveMemberResult result, string fileName) => result.Changes.Single(c => Path.GetFileName(c.Key.ToString()) == fileName).Value;

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;
}
