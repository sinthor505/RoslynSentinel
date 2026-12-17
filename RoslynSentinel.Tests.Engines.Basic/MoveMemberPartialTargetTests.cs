using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// plan_resolver_write_residue Step 6 (test T4): MoveMember into a partial target. A partial target spread over
// two files is ambiguous unless targetFilePath names the part; a partial base type honours targetFilePath; a
// partial source's members are found in whichever part declares them.
[TestFixture]
[Category("MemberRefactoringEngine")]
[Category("MoveMemberPartialTarget")]
public class MoveMemberPartialTargetTests
{
    private const string Eol = "\r\n";

    [Test]
    public async Task TargetPartialAcrossTwoFiles_NoTargetFilePath_IsAmbiguous()
    {
        var sourceText = Lines("public class Source", "{", "    public static int Helper() => 1;", "}");
        var partA = Lines("public partial class Target", "{", "}");
        var partB = Lines("public partial class Target", "{", "    public int Size() => 0;", "}");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceText), ("TargetA.cs", partA), ("TargetB.cs", partB));
        var engine = CreateEngine(workspace);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", new[] { "Helper" }, "Target", null, CancellationToken.None));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2), "One candidate row per declaring part");
        Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceText), "A refused call must not write.");
        Assert.That(workspace.ReadText("TargetA.cs"), Is.EqualTo(partA), "A refused call must not write.");
        Assert.That(workspace.ReadText("TargetB.cs"), Is.EqualTo(partB), "A refused call must not write.");
    }

    [Test]
    public async Task TargetPartialAcrossTwoFiles_TargetFilePathNamesPartB_WritesIntoPartB()
    {
        var sourceText = Lines("public class Source", "{", "    public static int Helper() => 1;", "}");
        var partA = Lines("public partial class Target", "{", "}");
        var partB = Lines("public partial class Target", "{", "    public int Size() => 0;", "}");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceText), ("TargetA.cs", partA), ("TargetB.cs", partB));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", new[] { "Helper" }, "Target", workspace.PathOf("TargetB.cs"), CancellationToken.None);

        Assert.That(TextAfter(result, workspace, "TargetB.cs"), Does.Contain("public static int Helper() => 1;"));
        Assert.That(TextAfter(result, workspace, "TargetA.cs"), Does.Not.Contain("Helper"), "The member must not land in part A");
        Assert.That(TextAfter(result, workspace, "Source.cs"), Does.Not.Contain("Helper"), "The member must leave the source");
    }

    [Test]
    public async Task TargetPartialPartsInOneFile_NoTargetFilePath_Proceeds()
    {
        var sourceText = Lines("public class Source", "{", "    public static int Helper() => 1;", "}");
        var targets = Lines("public partial class Target", "{", "}", "", "public partial class Target", "{", "    public int Size() => 0;", "}");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceText), ("Targets.cs", targets));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", new[] { "Helper" }, "Target", null, CancellationToken.None);

        Assert.That(TextAfter(result, workspace, "Targets.cs"), Does.Contain("public static int Helper() => 1;"));
        Assert.That(TextAfter(result, workspace, "Source.cs"), Does.Not.Contain("Helper"), "The member must leave the source");
    }

    [Test]
    public async Task BaseTypePartialAcrossFiles_TargetFilePathHonoured()
    {
        var baseA = Lines("public partial class Base", "{", "}");
        var baseB = Lines("public partial class Base", "{", "}");
        var sourceText = Lines("public class Derived : Base", "{", "    public int Move() => 1;", "}");
        using var workspace = InMemoryWorkspace.Create(("BaseA.cs", baseA), ("BaseB.cs", baseB), ("Source.cs", sourceText));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Derived", new[] { "Move" }, "Base", workspace.PathOf("BaseB.cs"), CancellationToken.None);

        Assert.That(TextAfter(result, workspace, "BaseB.cs"), Does.Contain("Move() => 1;"));
        Assert.That(TextAfter(result, workspace, "BaseA.cs"), Does.Not.Contain("Move()"), "The member must not land in part A");
        Assert.That(TextAfter(result, workspace, "Source.cs"), Does.Not.Contain("Move()"), "The member must leave the derived class");
    }

    [Test]
    public async Task BaseTypePartialAcrossFiles_NoTargetFilePath_IsAmbiguous()
    {
        var baseA = Lines("public partial class Base", "{", "}");
        var baseB = Lines("public partial class Base", "{", "}");
        var sourceText = Lines("public class Derived : Base", "{", "    public int Move() => 1;", "}");
        using var workspace = InMemoryWorkspace.Create(("BaseA.cs", baseA), ("BaseB.cs", baseB), ("Source.cs", sourceText));
        var engine = CreateEngine(workspace);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Derived", new[] { "Move" }, "Base", null, CancellationToken.None));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2), "One candidate row per declaring part");
    }

    [Test]
    public async Task SourceMemberInOtherPart_MovesWithThatPartAsSource()
    {
        var sourceText = Lines("public partial class Source", "{", "    public int Get() => 1;", "}", "", "public class Target", "{", "}");
        var otherText = Lines("public partial class Source", "{", "    public static int Other() => 2;", "}");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceText), ("SourceOther.cs", otherText));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", new[] { "Other" }, "Target", null, CancellationToken.None);

        Assert.That(TextAfter(result, workspace, "Source.cs"), Does.Contain("public static int Other() => 2;"), "Other lands in Target, which is in Source.cs");
        Assert.That(TextAfter(result, workspace, "Source.cs"), Does.Contain("public int Get() => 1;"), "Get is untouched");
        Assert.That(TextAfter(result, workspace, "SourceOther.cs"), Does.Not.Contain("Other()"), "Other must leave the part it was declared in");
    }

    [Test]
    public async Task SourceMembersInTwoParts_IsAmbiguousWithOneRowPerFile()
    {
        var sourceText = Lines("public partial class Source", "{", "    public int Get() => 1;", "}", "", "public class Target", "{", "}");
        var otherText = Lines("public partial class Source", "{", "    public static int Other() => 2;", "}");
        using var workspace = InMemoryWorkspace.Create(("Source.cs", sourceText), ("SourceOther.cs", otherText));
        var engine = CreateEngine(workspace);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", new[] { "Get", "Other" }, "Target", null, CancellationToken.None));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2), "One candidate row per file holding a requested member");
        Assert.That(workspace.ReadText("Source.cs"), Is.EqualTo(sourceText), "A refused call must not write.");
        Assert.That(workspace.ReadText("SourceOther.cs"), Is.EqualTo(otherText), "A refused call must not write.");
    }

    [Test]
    public async Task InstanceMove_BareSameClassCall_NoReceiverField_LeavesCallSiteSkipped()
    {
        // Control for T17: no field of the target type, so the bare call to the moved method has no receiver to rewrite to.
        var mainText = Lines("namespace Main", "{", "    public class Target", "    {", "        public int Bar() => 2;", "    }", "", "    public class Source", "    {", "        public int Foo() => 1;", "        public int Use() => Foo();", "    }", "}");
        var otherText = Lines("namespace Other", "{", "    public class Target", "    {", "    }", "}");
        using var workspace = InMemoryWorkspace.Create(("Main.cs", mainText), ("OtherTarget.cs", otherText));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Main.cs"), "Source", new[] { "Foo" }, "Target", workspace.PathOf("Main.cs"), CancellationToken.None);

        Assert.That(result.SkippedCallSites, Has.Count.EqualTo(1), "The bare call is left unrewritten and reported as skipped");
        Assert.That(result.SkippedCallSites[0].LineNumber, Is.EqualTo(11), "The skipped call is the bare Foo() in Use");
        Assert.That(result.RewrittenCallSites, Is.Null.Or.Empty, "No receiver is rewritten");
        Assert.That(TextAfter(result, workspace, "Main.cs"), Does.Contain("public int Use() => Foo();"), "The bare call keeps its text");
    }

    [Test]
    public async Task InstanceMove_BareSameClassCall_FieldOfSameNamedTypeInOtherNamespace_IsNotUsedAsReceiver()
    {
        // plan_resolver_write_residue T17 (suspected bug): the receiver search matches field types by simple name, so a field of
        // Other.Target is taken as a receiver for Main.Target and the bare call is rewritten to this._t.Foo() on the wrong type.
        var mainText = Lines("namespace Main", "{", "    public class Target", "    {", "        public int Bar() => 2;", "    }", "", "    public class Source", "    {", "        private Other.Target _t = new Other.Target();", "        public int Foo() => 1;", "        public int Use() => Foo();", "    }", "}");
        var otherText = Lines("namespace Other", "{", "    public class Target", "    {", "    }", "}");
        using var workspace = InMemoryWorkspace.Create(("Main.cs", mainText), ("OtherTarget.cs", otherText));
        var engine = CreateEngine(workspace);

        var result = await engine.MoveMemberAsync(workspace.PathOf("Main.cs"), "Source", new[] { "Foo" }, "Target", workspace.PathOf("Main.cs"), CancellationToken.None);

        Assert.That(result.SkippedCallSites, Has.Count.EqualTo(1), "No receiver of type Main.Target exists, so the bare call is skipped as in the control");
        Assert.That(result.RewrittenCallSites, Is.Null.Or.Empty, "A field of Other.Target must not be used as the receiver");
        Assert.That(TextAfter(result, workspace, "Main.cs"), Does.Not.Contain("_t.Foo()"), "The call must not be rewritten onto the other Target's field");
        Assert.That(TextAfter(result, workspace, "Main.cs"), Does.Contain("public int Use() => Foo();"), "The bare call keeps its text");
    }

    /// <summary>The engine's new text for a file when it changed it, else the file's current text.</summary>
    private static string TextAfter(MoveMemberResult result, InMemoryWorkspace workspace, string fileName) =>
        result.Changes.Where(c => Path.GetFileName(c.Key.ToString()) == fileName).Select(c => c.Value).SingleOrDefault() ?? workspace.ReadText(fileName);

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static MemberMoveEngine CreateEngine(InMemoryWorkspace workspace) =>
        Support.Basic.TestTools.ToolContainer(workspace.Manager).GetRequiredService<MemberMoveEngine>();
}
