using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for error-code checks written against a string literal in the test projects (RoslynSentinel.Tests*). A literal such
// as "NotFound" is not tied to ToolErrorCode, so a renamed or mistyped code passes silently. Counts two forms, once per call:
// Assert.That(actual, Is.EqualTo("Literal")) or Is.Not.EqualTo("Literal") where actual reads an error code (ErrorCode, Code,
// FirstErrorCode, ["errorCode"], GetProperty("errorCode") or ErrorCodeOf(...)), and ErrorAssert.Is(error, "Literal").
// Counts are kept per file name in docs/known-literal-error-codes.txt.
[TestFixture]
[Category("Ratchet")]
public class LiteralErrorCodeRatchetTests
{
    private const string BaselineRelativePath = "docs/known-literal-error-codes.txt";
    private const string FailureAdvice = "Use a ToolErrorCode constant, adding one if the code has none.";

    private const string AssertName = "Assert";
    private const string ThatName = "That";
    private const string EqualToName = "EqualTo";
    private const string IsName = "Is";
    private const string NotName = "Not";
    private const string ErrorAssertName = "ErrorAssert";
    private const string ErrorAssertIsName = "Is";
    private const string ToStringName = "ToString";
    private const string GetValueName = "GetValue";
    private const string GetStringName = "GetString";
    private const string ErrorCodeOfName = "ErrorCodeOf";
    private const string GetPropertyName = "GetProperty";
    private const string JsonErrorCodeKey = "errorCode";

    private static readonly HashSet<string> CodeMemberNames = new(StringComparer.Ordinal) { "ErrorCode", "Code", "FirstErrorCode" };
    private static readonly Regex ErrorCodeLiteralPattern = new(@"^[A-Z][A-Za-z]+$", RegexOptions.CultureInvariant);

    private static readonly string[] HeaderLines =
    {
        "# Error-code checks written against a string literal in the test projects (RoslynSentinel.Tests*), per source file.",
        "# Counted by LiteralErrorCodeRatchetTests: Assert.That(error code, Is.EqualTo or Is.Not.EqualTo of a literal) and ErrorAssert.Is(error, literal).",
        "# Growth fails: use a ToolErrorCode constant, adding one if the code has none. A decrease passes with a warning.",
        "# Refresh after lowering counts: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run",
        "# LiteralErrorCodeRatchetTests.LiteralErrorCodeChecks_NeverExceedTheBaseline.",
        "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
    };

    [Test]
    public void LiteralErrorCodeChecks_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var counts = ScanRepo(repo);
        foreach (var (name, count) in counts)
        {
            TestContext.Out.WriteLine($"{name}: {count}");
        }

        Assert.That(counts, Is.Not.Empty, "The scan found no literal error-code checks; the scanner matches nothing.");
        SourceCountBaseline.Verify(repo, BaselineRelativePath, counts, HeaderLines, FailureAdvice);
    }

    [TestCase("Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(r?.Code, Is.Not.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(node[\"errorCode\"]!.GetValue<string>(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(json.GetProperty(\"errorCode\").ToString(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("ErrorAssert.Is(error, \"NotFound\");")]
    [TestCase("Assert.That(json.GetProperty(\"errorCode\").GetString(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(node[\"errorCode\"]?.GetValue<string>(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(result.ErrorCode?.ToString(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(body[\"errorData\"]?[\"errorCode\"]?.GetValue<string>(), Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(result?.ErrorData?.ErrorCode?.ToString(), Is.EqualTo(\"NotFound\"));")]
    public void Scanner_CountsLiteralErrorCodeCheck(string statement)
    {
        Assert.That(CountIn(Parse(WrapInMethod(statement))), Is.EqualTo(1));
    }

    [TestCase("Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));")]
    [TestCase("Assert.That(result.Name, Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(result.Code, Is.EqualTo(\"two words\"));")]
    [TestCase("// Assert.That(result.Code, Is.EqualTo(\"NotFound\"));")]
    [TestCase("Assert.That(result.ErrorCode?.Trim(), Is.EqualTo(\"NotFound\"));")]
    public void Scanner_IgnoresConstantsOtherReadsNonCodeLiteralsAndComments(string statement)
    {
        Assert.That(CountIn(Parse(WrapInMethod(statement))), Is.Zero);
    }

    private static SortedDictionary<string, int> ScanRepo(string repo)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (relativePath, root) in RepoSourceScan.ParseSources(repo, IncludeProject))
        {
            SourceCountBaseline.Tally(counts, Path.GetFileName(relativePath), CountIn(root));
        }

        return counts;
    }

    private static bool IncludeProject(string dirName) => dirName.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal);

    private static string WrapInMethod(string statement) =>
        "class C\n{\n    void M()\n    {\n        " + statement + "\n    }\n}\n";

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static int CountIn(SyntaxNode root) =>
        root.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(IsLiteralErrorCodeCheck);

    private static bool IsLiteralErrorCodeCheck(InvocationExpressionSyntax call) =>
        IsAssertThat(call) ? IsLiteralEqualityCheck(call) : IsErrorAssertIs(call);

    private static bool IsAssertThat(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access
        && access.Name.Identifier.ValueText == ThatName
        && SimpleName(access.Expression) == AssertName;

    // Assert.That(actual, constraint[, message]): the constraint is Is.EqualTo(literal) or Is.Not.EqualTo(literal).
    private static bool IsLiteralEqualityCheck(InvocationExpressionSyntax call)
    {
        var args = call.ArgumentList.Arguments;
        return args.Count >= 2
            && IsErrorCodeRead(args[0].Expression)
            && IsEqualityOnLiteral(args[1].Expression);
    }

    private static bool IsEqualityOnLiteral(ExpressionSyntax constraint)
    {
        if (constraint is not InvocationExpressionSyntax call
            || call.Expression is not MemberAccessExpressionSyntax equalTo
            || equalTo.Name.Identifier.ValueText != EqualToName
            || call.ArgumentList.Arguments.Count != 1
            || !IsErrorCodeLiteral(call.ArgumentList.Arguments[0].Expression))
        {
            return false;
        }

        return IsIsReceiver(equalTo.Expression);
    }

    private static bool IsIsReceiver(ExpressionSyntax receiver) => receiver switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText == IsName,
        MemberAccessExpressionSyntax negation => negation.Name.Identifier.ValueText == NotName && SimpleName(negation.Expression) == IsName,
        _ => false,
    };

    private static bool IsErrorAssertIs(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access
        && access.Name.Identifier.ValueText == ErrorAssertIsName
        && SimpleName(access.Expression) == ErrorAssertName
        && call.ArgumentList.Arguments.Count >= 2
        && IsErrorCodeLiteral(call.ArgumentList.Arguments[1].Expression);

    private static bool IsErrorCodeLiteral(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal
        && literal.IsKind(SyntaxKind.StringLiteralExpression)
        && ErrorCodeLiteralPattern.IsMatch(literal.Token.ValueText);

    // Unwraps the null-forgiving operator, conditional access, parentheses, ToString(), GetString() and GetValue<T>() down to the read.
    private static bool IsErrorCodeRead(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedExpressionSyntax parenthesized => IsErrorCodeRead(parenthesized.Expression),
        PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression) => IsErrorCodeRead(suppressed.Operand),
        ConditionalAccessExpressionSyntax conditional when conditional.WhenNotNull is InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax } unwrap && IsUnwrapCall(unwrap) => IsErrorCodeRead(conditional.Expression),
        ConditionalAccessExpressionSyntax conditional => IsErrorCodeRead(conditional.WhenNotNull),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } unwrap when IsUnwrapCall(unwrap) => IsErrorCodeRead(access.Expression),
        MemberAccessExpressionSyntax access => CodeMemberNames.Contains(access.Name.Identifier.ValueText),
        MemberBindingExpressionSyntax binding => CodeMemberNames.Contains(binding.Name.Identifier.ValueText),
        IdentifierNameSyntax identifier => CodeMemberNames.Contains(identifier.Identifier.ValueText),
        ElementAccessExpressionSyntax element => IsJsonErrorCodeKey(element.ArgumentList),
        ElementBindingExpressionSyntax elementBinding => IsJsonErrorCodeKey(elementBinding.ArgumentList),
        InvocationExpressionSyntax read => IsErrorCodeOfCall(read),
        _ => false,
    };

    private static bool IsUnwrapCall(InvocationExpressionSyntax call)
    {
        var name = call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            _ => null,
        };
        return name == GetValueName || (name is ToStringName or GetStringName && call.ArgumentList.Arguments.Count == 0);
    }

    private static bool IsErrorCodeOfCall(InvocationExpressionSyntax call) => SimpleName(call.Expression) switch
    {
        ErrorCodeOfName => true,
        GetPropertyName => call.ArgumentList.Arguments.Count == 1 && IsStringLiteralEqualTo(call.ArgumentList.Arguments[0].Expression, JsonErrorCodeKey),
        _ => false,
    };

    private static bool IsJsonErrorCodeKey(BracketedArgumentListSyntax arguments) =>
        arguments.Arguments.Count == 1 && IsStringLiteralEqualTo(arguments.Arguments[0].Expression, JsonErrorCodeKey);

    private static bool IsStringLiteralEqualTo(ExpressionSyntax expression, string value) =>
        expression is LiteralExpressionSyntax literal
        && literal.IsKind(SyntaxKind.StringLiteralExpression)
        && literal.Token.ValueText == value;

    // The simple name of an identifier or member access: "Assert" in Assert and in NUnit.Framework.Assert, "Is" in Is.Not.
    private static string SimpleName(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => string.Empty,
    };
}
