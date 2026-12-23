using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// SDK-free-below-Tools ratchet (plan_sdk_free_below_tools.md, Step 7; R1 and R2). Common, Git, Engines.*, Services.*, AgentLoop and
// Rendering use no ModelContextProtocol namespace, except the files in docs/known-sdk-references-below-tools.txt, and Common.csproj
// has no ModelContextProtocol PackageReference.
// The scan is syntactic and per file: a file is an offender when a using (plain, global, static, alias target) or an outermost
// qualified name starts with ModelContextProtocol. Comments and string literals are ignored.
// Known limit: an expression-level member access chain (ModelContextProtocol.X.Member()) is not a qualified name node and is invisible.
// Baseline: one "<repo-relative path> | <reason>" line per file. The set must equal the baseline; a stale entry fails too.
// Growth rule: a new offender is fixed (move the SDK use up to Tools.* or Server.Advanced), not baselined, unless it is an AgentLoop
// or SubAgent client file (the Q1 allowlist). Refresh: SetBaseline.
[TestFixture]
[Category("Ratchet")]
public class SdkReferenceRatchetTests
{
    private const string SdkNamespace = "ModelContextProtocol";
    private const string BaselineRelativePath = "docs/known-sdk-references-below-tools.txt";

    private static readonly string[] BaselineHeader =
    {
        "# Source files below the Tools layer (Common, Git, Engines.*, Services.*, AgentLoop, Rendering) that use a ModelContextProtocol namespace.",
        "# Checked by SdkReferenceRatchetTests.NoSdkNamespaceUseBelowTools: the measured set must equal this list; a stale line fails too.",
        "# Growth fails: move the SDK use to Tools.* or Server.Advanced. Only AgentLoop and SubAgent client files are allowed (plan Q1).",
        "# Refresh after a deliberate change: set ROSLYNSENTINEL_UPDATE_CODE_RATCHET_BASELINES=1 and run the test; it keeps existing reasons.",
        "# Line format: <repo-relative path> | <reason>",
    };

    [Test]
    public void NoSdkNamespaceUseBelowTools()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var sources = RepoSourceScan.ParseSources(root, IsScannedProject);
        Assert.That(sources, Is.Not.Empty, "The scan found no .cs files; the repo root lookup is broken.");

        var offenders = sources
            .Where(source => CountSdkUses(source.Root) > 0)
            .Select(source => source.RelativePath)
            .ToList();

        SetBaseline.Verify(
            root,
            BaselineRelativePath,
            offenders,
            BaselineHeader,
            "Fix: move the ModelContextProtocol use up to a Tools.* project or Server.Advanced. Only AgentLoop and SubAgent client files may stay in the baseline.");
    }

    [Test]
    public void CommonProjectHasNoSdkPackageReference()
    {
        var root = RepoRootLocator.Find(AppContext.BaseDirectory);
        var path = Path.Combine(root, "RoslynSentinel.Common", "RoslynSentinel.Common.csproj");
        Assert.That(File.Exists(path), Is.True, path + " is missing");

        var sdkReferences = XDocument.Load(path).Descendants()
            .Where(element => element.Name.LocalName == "PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .Where(include => include.StartsWith(SdkNamespace, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.That(
            sdkReferences,
            Is.Empty,
            "RoslynSentinel.Common must not reference the MCP SDK; the SDK belongs to Tools.* and Server.Advanced: " + string.Join(", ", sdkReferences));
    }

    [Test]
    public void Scanner_FlagsUsingsAndQualifiedNames_IgnoresCommentsAndStrings()
    {
        var flagged = new[]
        {
            "using ModelContextProtocol.Client;\nnamespace A;\npublic class C { }",
            "global using ModelContextProtocol;\nnamespace A;\npublic class C { }",
            "using static ModelContextProtocol.Server.McpServerTool;\nnamespace A;\npublic class C { }",
            "using Sdk = ModelContextProtocol.Protocol;\nnamespace A;\npublic class C { }",
            "namespace A;\npublic class C { private ModelContextProtocol.Client.McpClient? _client; }",
        };
        var ignored = new[]
        {
            "namespace A;\n// using ModelContextProtocol.Client;\npublic class C { }",
            "namespace A;\npublic class C { private const string S = \"ModelContextProtocol.Client\"; }",
            "using RoslynSentinel.Common;\nnamespace A;\npublic class C { }",
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var text in flagged)
            {
                Assert.That(CountSdkUses(CSharpSyntaxTree.ParseText(text).GetRoot()), Is.EqualTo(1), "flagged: " + text);
            }

            foreach (var text in ignored)
            {
                Assert.That(CountSdkUses(CSharpSyntaxTree.ParseText(text).GetRoot()), Is.EqualTo(0), "ignored: " + text);
            }
        }
    }

    // Common, Git, Engines.*, Services.*, AgentLoop and Rendering (a top-level directory name; Tests.* never matches).
    private static bool IsScannedProject(string directoryName) =>
        directoryName is "RoslynSentinel.Common" or "RoslynSentinel.Git" or "RoslynSentinel.AgentLoop" or "RoslynSentinel.Rendering"
        || directoryName.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
        || directoryName.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal);

    private static bool IsSdkName(string name) =>
        name == SdkNamespace || name.StartsWith(SdkNamespace + ".", StringComparison.Ordinal);

    private static int CountSdkUses(SyntaxNode root)
    {
        var count = root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Count(directive => directive.Name is { } name && IsSdkName(name.ToString()));

        count += root.DescendantNodes().OfType<QualifiedNameSyntax>()
            .Count(name => name.Parent is not QualifiedNameSyntax
                && !name.Ancestors().OfType<UsingDirectiveSyntax>().Any()
                && IsSdkName(name.ToString()));
        return count;
    }
}
