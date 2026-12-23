using System.Reflection;

using ModelContextProtocol.Server;

using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class WorkspaceHealthSchemaTests
{
    [Test]
    public void GetWorkspaceHealth_HasNoVerifyParameter()
    {
        // Scans both tool assemblies so a later move of the tool between them needs no edit here.
        var methods = new[] { typeof(WorkspaceTools).Assembly, typeof(RoslynSentinel.Tools.Core.ToolCall).Assembly }
            .Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name == "GetWorkspaceHealth")
            .ToList();

        Assert.That(methods, Has.Count.EqualTo(1));
        var method = methods[0];

        Assert.That(method.GetParameters().Select(parameter => parameter.Name), Does.Not.Contain("verify").IgnoreCase);

        var resultType = method.ReturnType;
        if (resultType.IsGenericType && resultType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            resultType = resultType.GetGenericArguments()[0];
        }

        Assert.That(resultType.GetProperty("BuildVerification"), Is.Null);
    }
}
