using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Core.Docs;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Miss text of DocumentationTools (ProjectDoc action: read): a bare name that matches no file, a path-qualified name that matches no
// file, and a read of the fixed docType state file. The wanted name is ranked against the docs under docs/ (the docType's own files
// first) with a prefilled read retry, or the no-similar-name fact with the number of files searched, then the list option
// (plan_not_found_error_orientation, Step 5e slice 5). A read never writes, so each test also asserts the docs tree is unchanged.
[TestFixture]
[Category("DocumentationTools")]
public sealed class ProjectDocMissTests
{
    private string _solutionRoot = "";
    private DocumentationService _tools = null!;

    [SetUp]
    public void SetUp()
    {
        _solutionRoot = Path.Combine(Path.GetTempPath(), "ProjectDocMissTests", Path.GetRandomFileName());
        Directory.CreateDirectory(_solutionRoot);
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly)
        {
            SolutionPath = Path.Combine(_solutionRoot, "Fake.slnx")
        };
        _tools = new DocumentationService(workspaceManager, new SentinelHostOptions { OperatingMode = OperatingMode.Production }, NullLogger<DocumentationService>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_solutionRoot, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    private void WriteDoc(string relativePathUnderDocs, string content)
    {
        var fullPath = Path.Combine(_solutionRoot, "docs", relativePathUnderDocs);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private IReadOnlyList<string> DocsTree() =>
        Directory.GetFiles(Path.Combine(_solutionRoot, "docs"), "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToList();

    private SentinelCallToolResult<object> Read(DocType docType, string? name) =>
        Support.Basic.TestCall.Run(() => _tools.ProjectDocTool(reason: "test message", action: DocAction.read, docType: docType, name: name));

    private static void AssertMiss(SentinelCallToolResult<object> result, string listDocType)
    {
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData.Facts.OfType<ProjectDocListHint>().Select(f => f.DocType), Is.EqualTo(new[] { listDocType }));
    }

    private static IReadOnlyList<RetryInputsHint> Retries(SentinelCallToolResult<object> result) =>
        result.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();

    private static void AssertRetry(SentinelCallToolResult<object> result, string docType, string name)
    {
        var retry = Retries(result).Single();
        Assert.That(retry.Set, Is.EquivalentTo(new Dictionary<string, string> { ["docType"] = docType, ["name"] = name }));
        Assert.That(retry.Remove, Is.Empty);
    }

    // ---- bare name ----

    [Test]
    public void Read_MisspeltBareName_OffersTheNearDocWithARetryThatResolves()
    {
        WriteDoc(Path.Combine("current", "plans", "order-pricing-plan.md"), "plan content");
        var before = DocsTree();

        var result = Read(DocType.plan, "order-pricing-plam.md");

        AssertMiss(result, "plan");
        AssertRetry(result, "plan", "current/plans/order-pricing-plan.md");
        Assert.That(DocsTree(), Is.EqualTo(before), "A refused read must not write.");

        var retried = Read(DocType.plan, Retries(result).Single().Set["name"]);
        Assert.That(retried.IsError, Is.False, retried.ErrorData?.Message);
        Assert.That(((DocReadResult)retried.SuccessData!).Content, Is.EqualTo("plan content"), "The retry reads the offered doc.");
    }

    [Test]
    public void Read_NoSimilarBareName_CarriesOnlyTheListFact()
    {
        WriteDoc(Path.Combine("current", "plans", "order-pricing-plan.md"), "plan content");
        var before = DocsTree();

        var result = Read(DocType.plan, "zzz-unrelated.md");

        AssertMiss(result, "plan");
        Assert.That(Retries(result), Is.Empty);
        Assert.That(DocsTree(), Is.EqualTo(before), "A refused read must not write.");
    }

    // ---- path-qualified name ----

    [Test]
    public void Read_MisspeltPathQualifiedName_OffersTheNearDoc()
    {
        WriteDoc(Path.Combine("current", "plans", "order-pricing-plan.md"), "plan content");
        var before = DocsTree();

        var result = Read(DocType.plan, "plans/order-pricing-plam.md");

        AssertMiss(result, "plan");
        AssertRetry(result, "plan", "current/plans/order-pricing-plan.md");
        Assert.That(DocsTree(), Is.EqualTo(before), "A refused read must not write.");
    }

    [Test]
    public void Read_NoSimilarPathQualifiedName_CarriesOnlyTheListFact()
    {
        WriteDoc(Path.Combine("current", "plans", "order-pricing-plan.md"), "plan content");

        var result = Read(DocType.plan, "plans/zzz-unrelated.md");

        AssertMiss(result, "plan");
        Assert.That(Retries(result), Is.Empty);
    }

    // ---- ambiguous name ----

    [Test]
    public void Read_AmbiguousBasename_CarriesOneResolvingRetryPerMatch()
    {
        WriteDoc(Path.Combine("current", "plans", "a", "01-baseline.md"), "content A");
        WriteDoc(Path.Combine("current", "plans", "b", "01-baseline.md"), "content B");

        var result = Read(DocType.plan, "01-baseline");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var names = Retries(result).Select(r => r.Set["name"]).ToList();
        Assert.That(names, Is.EqualTo(new[] { "a/01-baseline.md", "b/01-baseline.md" }));
        Assert.That(((DocReadResult)Read(DocType.plan, names[1]).SuccessData!).Content, Is.EqualTo("content B"));
    }

    // ---- docType state: the path is fixed, so the miss offers the documentation list (and a near doc when one exists) ----

    [Test]
    public void Read_MissingStateFileWithANearDoc_OffersTheNearDocAsADocumentationRead()
    {
        WriteDoc("migration-state.yml", "state: other");
        var before = DocsTree();

        var result = Read(DocType.state, null);

        AssertMiss(result, "documentation");
        AssertRetry(result, "documentation", "migration-state.yml");
        Assert.That(DocsTree(), Is.EqualTo(before), "A refused read must not write.");
    }
}
