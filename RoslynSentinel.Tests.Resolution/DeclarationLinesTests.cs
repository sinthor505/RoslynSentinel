using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

[TestFixture]
public class DeclarationLinesTests
{
    [Test]
    public void IdentifierLine_AttributedMethod_SkipsAttributeLines()
    {
        const string source = """
            class C
            {
                [System.Obsolete]
                public void Run(int x) { }
            }
            """;

        Assert.That(LineOf<MethodDeclarationSyntax>(source), Is.EqualTo("public void Run(int x) { }"));
    }

    [Test]
    public void IdentifierLine_MultiLineField_ReturnsTheDeclaratorLine()
    {
        const string source = """
            class C
            {
                [System.NonSerialized]
                private readonly
                    int _count = 1;
            }
            """;

        Assert.Multiple(() =>
        {
            Assert.That(LineOf<FieldDeclarationSyntax>(source), Is.EqualTo("int _count = 1;"));
            Assert.That(LineOf<VariableDeclaratorSyntax>(source), Is.EqualTo("int _count = 1;"));
        });
    }

    [Test]
    public void IdentifierLine_EnumMember_ReturnsItsLine()
    {
        const string source = """
            enum Colour
            {
                [System.Obsolete]
                Red = 1,
            }
            """;

        Assert.That(LineOf<EnumMemberDeclarationSyntax>(source), Is.EqualTo("Red = 1,"));
    }

    private static string LineOf<TNode>(string source)
        where TNode : SyntaxNode
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var node = tree.GetRoot().DescendantNodes().OfType<TNode>().First();
        return DeclarationLines.IdentifierLine(node, tree.GetText());
    }
}
