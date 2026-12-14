using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class MemberSelectionSignatureTests
{
    private static BaseMethodDeclarationSyntax Declaration(string source)
    {
        return (BaseMethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(source)!;
    }

    [Test]
    public void NamesIgnored_BothFormsMatch()
    {
        var declaration = Declaration("int Run(int x) => 0;");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(int x)"), Is.True);
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(int)"), Is.True);
    }

    [Test]
    public void DifferentTypes_DoNotMatch()
    {
        var declaration = Declaration("int Run(int x) => 0;");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(string)"), Is.False);
    }

    [Test]
    public void Constructor_Matches()
    {
        var declaration = Declaration("public Svc(int a) { }");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Svc(int)"), Is.True);
    }

    [Test]
    public void GenericMethod_BareParameterTypes_Match()
    {
        var declaration = Declaration("void Run<T>(T value) { }");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run<T>(T)"), Is.True);
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(T)"), Is.True);
    }

    [Test]
    public void RefOutParams_AreSignificant()
    {
        var declaration = Declaration("void Run(ref int x) { }");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(ref int)"), Is.True);
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(int x)"), Is.False);
    }

    [Test]
    public void DottedType_Matches()
    {
        var declaration = Declaration("void Run(System.Text.StringBuilder sb) { }");

        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declaration, "Run(System.Text.StringBuilder)"), Is.True);
    }

    [Test]
    public void SignatureEntryOf_RoundTripsThroughMatchesSignature()
    {
        string[] sources =
        {
            "void Run() { }",
            "void Run(int a) { }",
            "void Run(ref int a) { }",
            "void Run(string? s) { }",
            "void Run<T>(T v) { }",
            "void Run(int a, string b) { }",
        };
        var declarations = sources.Select(Declaration).ToList();

        for (var i = 0; i < declarations.Count; i++)
        {
            var entry = RoslynSentinel.Engines.Core.Resolution.SignatureEntries.SignatureEntryOf(declarations[i]);
            Assert.That(entry, Is.Not.Null);
            for (var j = 0; j < declarations.Count; j++)
            {
                Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.MatchesSignature(declarations[j], entry!), Is.EqualTo(i == j), $"entry {entry} against overload {j}");
            }
        }
    }

    [Test]
    public void NameOf_StripsSignatureAndTypeParameters()
    {
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.NameOf("Run(int x)"), Is.EqualTo("Run"));
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.NameOf("Run<T>(T)"), Is.EqualTo("Run"));
        Assert.That(RoslynSentinel.Engines.Core.Resolution.SignatureEntries.NameOf("Run"), Is.EqualTo("Run"));
    }
}
