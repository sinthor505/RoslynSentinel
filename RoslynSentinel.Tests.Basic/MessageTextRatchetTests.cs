using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Engines.Basic;

// Ratchet for message-text checks. A message-text check is one assertion that reads wording: an Assert.That whose actual
// value is a message-like member (Message, Hint, Detail, Summary, ...) or a local initialised from one and whose constraint
// has a text matcher (Contains, StartsWith, Matches, EqualTo with a string, ...); a text matcher that reads a .Message of a
// non-message actual value; a Contains/StartsWith/EndsWith/IndexOf on a message-like receiver inside an Assert.That actual
// value; and an ErrorAssert.Is with a distinguishing fragment. The counts are kept per test file name in
// docs/known-long-message-pins.txt: growth fails (assert a code or a typed field instead), a decrease passes with a warning
// to lower the baseline. Classes and methods marked [Category("MessageTextSubject")] are exempt.
[TestFixture]
[Category("Ratchet")]
[Category("MessageTextRatchet")]
public class MessageTextRatchetTests
{
    private const string BaselineRelativePath = "docs/known-long-message-pins.txt";
    private const string UpdateEnvVar = "ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE";
    private const string ExemptCategory = "MessageTextSubject";
    private const string TestProjectPrefix = "RoslynSentinel.Tests";

    private static readonly string[] MessageMemberNames =
    {
        "Message", "ErrorMessage", "StatusMessage", "Hint", "Detail", "Details", "Reason", "Next", "Error",
        "Summary", "Msg", "Note", "Warning", "WarningDetails",
    };

    private static readonly string[] TextMatcherNames =
    {
        "Contain", "Contains", "StartWith", "StartsWith", "EndWith", "EndsWith", "Match", "Matches", "Substring",
    };

    private static readonly string[] TextInvocationNames = { "Contains", "StartsWith", "EndsWith", "IndexOf" };

    [Test]
    public void LongMessagePins_NeverExceedTheBaseline()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var (files, projects) = ScanTestProjects(repo);
        var total = projects.Values.Sum();
        foreach (var (project, count) in projects)
        {
            TestContext.Out.WriteLine($"{project}: {count}");
        }

        TestContext.Out.WriteLine($"grand total: {total}");
        var baselinePath = Path.Combine(repo, BaselineRelativePath);

        if (Environment.GetEnvironmentVariable(UpdateEnvVar) == "1")
        {
            WriteBaseline(baselinePath, files);
            TestContext.Out.WriteLine($"baseline files: {files.Count}; total checks: {total}");
            return;
        }

        var baseline = LoadBaseline(baselinePath);
        var problems = new List<string>();
        var lower = new List<string>();
        foreach (var file in files.Keys.Union(baseline.Keys, StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal))
        {
            files.TryGetValue(file, out var count);
            baseline.TryGetValue(file, out var allowed);
            if (count > allowed)
            {
                problems.Add(
                    $"NEW message text check in {file}: {count} checks, baseline {allowed}. Options: assert the code or a typed field (ErrorAssert.Is(error, ToolErrorCode.X) without a fragment, result.Code, StructuredDetail); report SIGNAL-GAP when no code or field identifies the failure; [Category(\"MessageTextSubject\")] when the wording is the behaviour under test. See docs/current/references/reference_nunit5_test_conventions.md, What to assert.");
            }
            else if (count < allowed)
            {
                lower.Add($"{file} to {count}");
            }
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine, problems));
        if (lower.Count > 0)
        {
            Assert.Warn($"lower the baseline in {BaselineRelativePath} for {string.Join("; ", lower)} (the ratchet only shrinks)");
        }
    }

    [Test]
    public void Scan_OneCharacterLiteralCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\")"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_MessageTextSubjectClassIsSkipped()
    {
        var literal = new string('a', 35);

        var count = CountMessageTextChecks(PinSource("Does.Contain(\"" + literal + "\")", classAttributes: "[Category(\"MessageTextSubject\")]"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_MessageTextSubjectMethodIsSkipped()
    {
        var literal = new string('a', 35);

        var count = CountMessageTextChecks(PinSource("Does.Contain(\"" + literal + "\")", methodAttributes: "[Category(\"MessageTextSubject\")]"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_NonMessageExpressionIsIgnored()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\")", member: "result.Status"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_InterpolatedLiteralCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain($\"the value {name} is not allowed in this position\")"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_DoesNotContainCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Not.Contain(\"a\")"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_AndChainCountsEachLiteral()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\").And.Contain(\"b\")"));

        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public void Scan_NullForgivingAndConditionalAccessAreLookedThrough()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\")", member: "error?.Message!"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_EqualToStringLiteralCounts()
    {
        var count = CountMessageTextChecks(PinSource("Is.EqualTo(\"a\")"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_EqualToEnumMemberDoesNotCount()
    {
        var count = CountMessageTextChecks(PinSource("Is.EqualTo(SomeEnum.X)", member: "error.Reason"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_VariableArgumentToContainCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(expected)"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_StartWithCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.StartWith(\"a\")"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_SummaryMemberCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\")", member: "result.Summary"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_LocalInitialisedFromMessageCounts()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(\"a\")", member: "m", preamble: "var m = error!.Message;"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_ThrowsWithMessageContainsCounts()
    {
        var count = CountMessageTextChecks(PinSource("Throws.TypeOf<InvalidOperationException>().With.Message.Contains(\"a\")", member: "ex"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_LambdaFirstArgumentMessageContainsCounts()
    {
        var count = CountMessageTextChecks(PinSource("Is.True", member: "findings.Any(f => f.Message.Contains(\"a\"))"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_ErrorAssertWithFragmentCounts()
    {
        var count = CountMessageTextChecks(MethodSource("ErrorAssert.Is(error, ToolErrorCode.X, \"some fragment\");"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_ErrorAssertWithoutFragmentDoesNotCount()
    {
        var count = CountMessageTextChecks(MethodSource("ErrorAssert.Is(error, ToolErrorCode.X);"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_ErrorAssertWithNullFragmentDoesNotCount()
    {
        var count = CountMessageTextChecks(MethodSource("ErrorAssert.Is(error, ToolErrorCode.X, null);"));

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public void Scan_MatcherInsideMatcherArgumentCountsOnce()
    {
        var count = CountMessageTextChecks(PinSource("Does.Contain(Does.Contain(\"a\"))"));

        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public void Scan_IsNotNullAndIsEmptyOnMessageDoNotCount()
    {
        var count = CountMessageTextChecks(MethodSource("Assert.That(error.Message, Is.Not.Null); Assert.That(error.Message, Is.Empty);"));

        Assert.That(count, Is.EqualTo(0));
    }

    private static int CountMessageTextChecks(string sourceText)
    {
        var root = CSharpSyntaxTree.ParseText(sourceText).GetRoot();
        var count = 0;
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (IsExempt(invocation))
            {
                continue;
            }

            if (IsAssertThat(invocation))
            {
                count += CountAssertThat(invocation);
            }
            else if (IsErrorAssertIs(invocation) && HasDistinguishingFragment(invocation))
            {
                count++;
            }
        }

        return count;
    }

    private static int CountAssertThat(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList.Arguments;
        if (arguments.Count == 0)
        {
            return 0;
        }

        var actual = arguments[0].Expression;
        var count = 0;
        if (arguments.Count >= 2)
        {
            var actualIsMessageLike = IsMessageLike(actual);
            var matchers = new List<InvocationExpressionSyntax>();
            CollectTextMatchers(arguments[1].Expression, matchers);
            foreach (var matcher in matchers)
            {
                if (actualIsMessageLike || ReachesMessageMember(matcher.Expression))
                {
                    count++;
                }
            }
        }

        foreach (var call in actual.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is MemberAccessExpressionSyntax access
                && TextInvocationNames.Contains(access.Name.Identifier.ValueText)
                && IsMessageLike(access.Expression))
            {
                count++;
            }
        }

        return count;
    }

    // Walks the constraint chain (receivers, both sides of & and |) without descending into matcher arguments.
    private static void CollectTextMatchers(ExpressionSyntax? node, List<InvocationExpressionSyntax> into)
    {
        switch (node)
        {
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.BitwiseAndExpression) || binary.IsKind(SyntaxKind.BitwiseOrExpression):
                CollectTextMatchers(binary.Left, into);
                CollectTextMatchers(binary.Right, into);
                return;
            case ParenthesizedExpressionSyntax parenthesized:
                CollectTextMatchers(parenthesized.Expression, into);
                return;
            case InvocationExpressionSyntax invocation:
                if (IsTextMatcher(invocation))
                {
                    into.Add(invocation);
                }

                CollectTextMatchers(invocation.Expression, into);
                return;
            case MemberAccessExpressionSyntax access:
                CollectTextMatchers(access.Expression, into);
                return;
            default:
                return;
        }
    }

    private static bool IsTextMatcher(InvocationExpressionSyntax invocation)
    {
        if (IsNamed(invocation.Expression, "EqualTo"))
        {
            return invocation.ArgumentList.Arguments.Count > 0 && ContainsStringText(invocation.ArgumentList.Arguments[0].Expression);
        }

        return TextMatcherNames.Any(name => IsNamed(invocation.Expression, name));
    }

    private static bool ContainsStringText(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.StringLiteralExpression),
        InterpolatedStringExpressionSyntax => true,
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) => ContainsStringText(binary.Left) || ContainsStringText(binary.Right),
        _ => false,
    };

    // True when a .Message member access or a .Property("Message") call sits in the receiver chain of a matcher.
    private static bool ReachesMessageMember(ExpressionSyntax? node)
    {
        var current = node;
        while (current is not null)
        {
            switch (current)
            {
                case MemberAccessExpressionSyntax access:
                    if (access.Name.Identifier.ValueText == "Message")
                    {
                        return true;
                    }

                    current = access.Expression;
                    break;
                case InvocationExpressionSyntax invocation:
                    if (IsNamed(invocation.Expression, "Property")
                        && invocation.ArgumentList.Arguments.Count > 0
                        && invocation.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literal
                        && literal.Token.ValueText == "Message")
                    {
                        return true;
                    }

                    current = invocation.Expression;
                    break;
                default:
                    return false;
            }
        }

        return false;
    }

    private static bool IsErrorAssertIs(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member
        && member.Name.Identifier.ValueText == "Is"
        && LastIdentifier(member.Expression) == "ErrorAssert";

    private static bool HasDistinguishingFragment(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList.Arguments;
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var isFragment = argument.NameColon is { Name.Identifier.ValueText: "distinguishingFragment" }
                || (argument.NameColon is null && index == 2);
            if (isFragment && !IsNullLiteral(argument.Expression))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNullLiteral(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.NullLiteralExpression);

    private static string PinSource(string constraint, string classAttributes = "", string methodAttributes = "", string member = "error.Message", string preamble = "") =>
        MethodSource($"{preamble} Assert.That({member}, {constraint});", classAttributes, methodAttributes);

    private static string MethodSource(string statements, string classAttributes = "", string methodAttributes = "") => $$"""
        using NUnit.Framework;

        {{classAttributes}}
        public class Sample
        {
            {{methodAttributes}}
            [Test]
            public void Runs()
            {
                {{statements}}
            }
        }
        """;

    private static (SortedDictionary<string, int> Files, SortedDictionary<string, int> Projects) ScanTestProjects(string repo)
    {
        var files = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var projects = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var projectDir in Directory.EnumerateDirectories(repo, TestProjectPrefix + "*").OrderBy(dir => dir, StringComparer.Ordinal))
        {
            var projectTotal = 0;
            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                var segments = Path.GetRelativePath(repo, file).Split('\\', '/');
                if (segments.Any(segment => segment is "bin" or "obj" or "Worktree"))
                {
                    continue;
                }

                var checks = CountMessageTextChecks(File.ReadAllText(file));
                projectTotal += checks;
                if (checks == 0)
                {
                    continue;
                }

                var name = Path.GetFileName(file);
                files.TryGetValue(name, out var existing);
                files[name] = existing + checks;
            }

            projects[Path.GetFileName(projectDir)] = projectTotal;
        }

        return (files, projects);
    }

    private static bool IsAssertThat(InvocationExpressionSyntax invocation)
    {
        if (invocation.Expression is not MemberAccessExpressionSyntax member)
        {
            return false;
        }

        return member.Expression is IdentifierNameSyntax target
            && target.Identifier.ValueText == "Assert"
            && member.Name.Identifier.ValueText == "That";
    }

    // Message-like: the last identifier is a message member name (case-insensitive), or a plain identifier that is a local
    // of the same enclosing member initialised from one (var m = ex!.Message;).
    private static bool IsMessageLike(ExpressionSyntax expression)
    {
        var name = LastIdentifier(expression);
        if (name is null)
        {
            return false;
        }

        if (MessageMemberNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return expression is IdentifierNameSyntax identifier && IsLocalFromMessage(identifier);
    }

    private static bool IsLocalFromMessage(IdentifierNameSyntax identifier)
    {
        var name = identifier.Identifier.ValueText;
        var member = identifier.Ancestors().FirstOrDefault(node => node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
        if (member is null)
        {
            return false;
        }

        return member.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(declarator =>
            declarator.Identifier.ValueText == name
            && declarator.Initializer is { Value: var value }
            && LastIdentifier(value) is { } source
            && MessageMemberNames.Contains(source, StringComparer.OrdinalIgnoreCase));
    }

    private static string? LastIdentifier(ExpressionSyntax expression)
    {
        var current = expression;
        while (true)
        {
            switch (current)
            {
                case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    current = postfix.Operand;
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    current = parenthesized.Expression;
                    break;
                case ConditionalAccessExpressionSyntax conditional:
                    current = conditional.WhenNotNull;
                    break;
                case MemberBindingExpressionSyntax binding:
                    return binding.Name.Identifier.ValueText;
                case MemberAccessExpressionSyntax access:
                    return access.Name.Identifier.ValueText;
                case IdentifierNameSyntax identifier:
                    return identifier.Identifier.ValueText;
                default:
                    return null;
            }
        }
    }

    private static bool IsNamed(ExpressionSyntax expression, string name) => expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == name,
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText == name,
        _ => false,
    };

    private static bool IsExempt(SyntaxNode node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is TypeDeclarationSyntax type && HasExemptCategory(type.AttributeLists))
            {
                return true;
            }

            if (current is MethodDeclarationSyntax method && HasExemptCategory(method.AttributeLists))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasExemptCategory(SyntaxList<AttributeListSyntax> lists) =>
        lists.SelectMany(list => list.Attributes).Any(IsExemptCategory);

    private static bool IsExemptCategory(AttributeSyntax attribute) =>
        ShortName(attribute.Name.ToString()) == "Category"
        && attribute.ArgumentList is { Arguments: { Count: > 0 } arguments }
        && arguments[0].Expression is LiteralExpressionSyntax literal
        && literal.Token.ValueText == ExemptCategory;

    private static string ShortName(string qualifiedName)
    {
        var dot = qualifiedName.LastIndexOf('.');
        return dot < 0 ? qualifiedName : qualifiedName[(dot + 1)..];
    }

    private static Dictionary<string, int> LoadBaseline(string path)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return result;
        }

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var split = line.LastIndexOf(" | ", StringComparison.Ordinal);
            if (split < 0 || !int.TryParse(line[(split + 3)..], out var count))
            {
                throw new InvalidDataException("Malformed message-text baseline line: " + line);
            }

            result[line[..split]] = count;
        }

        return result;
    }

    private static void WriteBaseline(string path, SortedDictionary<string, int> found)
    {
        var lines = new List<string>
        {
            "# Message-text checks per test file (message-text ratchet baseline). Counted by MessageTextRatchetTests.",
            "# The file name still says \"long\" although every message-text check counts, not only long literals; the name is kept.",
            "# A check is an Assert.That reading a message member with a text matcher, a text matcher on a .Message, or an ErrorAssert.Is fragment.",
            "# Growth fails: assert a code or a typed field instead of wording. A decrease passes with a warning.",
            "# Classes and methods marked [Category(\"MessageTextSubject\")] are not counted.",
            "# Refresh after lowering checks: set ROSLYNSENTINEL_UPDATE_LONG_MESSAGE_BASELINE=1 and run",
            "# MessageTextRatchetTests.LongMessagePins_NeverExceedTheBaseline.",
            "# Line format: <File.cs> | <count> (file name, not path; equal names are summed)",
        };
        lines.AddRange(found.Select(pair => $"{pair.Key} | {pair.Value}"));
        File.WriteAllLines(path, lines);
    }
}
