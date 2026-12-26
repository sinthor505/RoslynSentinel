using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using NUnit.Framework;

using RoslynSentinel.Engines.Core.Support;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class MoveMemberCommentRuleTests
{
    private static (string Remaining, string Moved) MoveM(string source)
    {
        var text = SourceText.From(source);
        var member = CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "M");
        var edits = MoveMemberTextEdits.BuildSourceEdits(text, [member], [], out var inside);
        var moved = MoveMemberTextEdits.BuildMovedMemberText(text, member, inside, "    ", "    ", "\n");
        return (MoveMemberTextEdits.ApplyChanges(text, edits), moved);
    }

    [TestCase("    // Section divider")]
    [TestCase("    /* Section divider */")]
    [TestCase("    #region Section")]
    public void DetachedCommentOrRegionLine_StaysInSource_AdjacentCommentMoves(string above)
    {
        var (remaining, moved) = MoveM($"class A\n{{\n{above}\n\n    // About M.\n    void M() {{ }}\n\n    void N() {{ }}\n}}\n");

        Assert.That(remaining, Is.EqualTo($"class A\n{{\n{above}\n\n    void N() {{ }}\n}}\n"));
        Assert.That(moved, Is.EqualTo("    // About M.\n    void M() { }"));
    }

    [Test]
    public void DocCommentFollowedByBlankLine_Moves()
    {
        var (remaining, moved) = MoveM("class A\n{\n    /// <summary>M.</summary>\n\n    void M() { }\n}\n");

        Assert.That(remaining, Does.Not.Contain("<summary>"));
        Assert.That(moved, Does.Contain("<summary>"));
    }

    [Test]
    public void IfGuardSeparatedByBlankLine_IsNotLeftBehind()
    {
        var (_, moved) = MoveM("class A\n{\n    // Guarded.\n#if DEBUG\n\n#else\n\n    void M() { }\n#endif\n}\n");

        Assert.That(moved, Does.Contain("#else"));
    }
}
