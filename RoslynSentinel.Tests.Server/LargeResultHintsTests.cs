using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("WorkspaceTools")]
public class LargeResultHintsTests
{
    // The hint catalog force-loads only Tools.*; GetLargeResult is declared by the server assembly.
    [OneTimeSetUp]
    public void LoadServerToolAssembly() => _ = typeof(LargeResultTools).Assembly;

    [Test]
    public void FetchCall_EmitsReasonAndResultId()
    {
        var call = LargeResultHints.FetchCall("abc123");

        Assert.That(call, Does.StartWith("GetLargeResult(").And.Contain("reason: \""));
        Assert.That(call, Does.Contain("resultId: \"abc123\""));
    }

    [Test]
    public void FetchCall_AppendsOffsetAndPathOnlyWhenSupplied()
    {
        Assert.That(LargeResultHints.FetchCall("abc123"), Does.Not.Contain("offset:").And.Not.Contain("path:"));
        Assert.That(LargeResultHints.FetchCall("abc123", 10, "successData.items"), Does.Contain(", offset: 10, path: "));
        Assert.That(LargeResultHints.FetchCall("abc123", offset: 5), Does.Contain(", offset: 5)").And.Not.Contain("path:"));
    }

    // Guard: a required GetLargeResult parameter missing from the hint would make the first call fail.
    [Test]
    public void FetchCall_NamesEveryRequiredGetLargeResultParameter()
    {
        var parameters = typeof(LargeResultTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Single(m => m.GetCustomAttributes<McpServerToolAttribute>().Any(a => a.Name == "GetLargeResult"))
            .GetParameters()
            .Where(p => !p.HasDefaultValue && p.ParameterType != typeof(CancellationToken))
            .Select(p => p.Name!)
            .ToList();
        var idCall = LargeResultHints.FetchCall("abc123");

        foreach (var name in parameters)
        {
            Assert.That(idCall, Does.Contain($"{name}: "), $"GetLargeResult requires '{name}'; add it to LargeResultHints.FetchCall.");
        }

        var reason = Regex.Match(idCall, "reason: \"([^\"]*)\"").Groups[1].Value.Trim();
        Assert.That(reason.Length, Is.GreaterThanOrEqualTo(ToolCallReasonJsonConverter.MinLength));
        Assert.That(reason, Does.Contain(" "));
    }
}
