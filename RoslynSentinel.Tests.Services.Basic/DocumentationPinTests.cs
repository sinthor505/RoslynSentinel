using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Core.Docs;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Services.Basic;

// Full-wording pins of the ProjectDoc refusal and miss sentences, through DocumentationTools.ProjectDocTool. Each pin is
// Is.EqualTo on the whole message (D13: Does.Contain pins are counted by MessageTextRatchetTests). Next steps are facts.
// OperatingMode is Production because trailers/validate/close are refused in Testing. No git fixture: none of these sites runs git.
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationPinTests
{
    private string _solutionRoot = "";
    private DocumentationService _tools = null!;

    [SetUp]
    public void SetUp()
    {
        _solutionRoot = Path.Combine(Path.GetTempPath(), "DocumentationPinTests", Path.GetRandomFileName());
        Directory.CreateDirectory(_solutionRoot);
        WriteDoc(Path.Combine("current", "plans", "order-pricing-plan.md"), "plan content");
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

    [Test]
    public void Pin_ValidateUnknownId_Sentence()
    {
        var result = TestCall.Run(() => _tools.ProjectDocTool(reason: "pin validate of an unknown doc id", action: DocAction.validate, docType: DocType.documentation, name: "no-such-doc"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var success = (DocTrailerIdResult)result.SuccessData!;
        Assert.That(success.Message, Is.EqualTo(
            "No doc with ID 'no-such-doc' exists. Searched: every *.md file under docs/ (recursive, Worktree folders skipped; 1 docs scanned), "
            + "comparing the file name without its extension to the ID exactly (case-sensitive; no prefix or fuzzy match)."));
        Assert.That(success.Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.IdNotFound));
    }

    [Test]
    public void Pin_CloseUnknownId_Sentence()
    {
        var result = TestCall.Run(() => _tools.ProjectDocTool(reason: "pin close of an unknown doc id", action: DocAction.close, docType: DocType.documentation, name: "no-such-doc", content: "IMPLEMENTED (abcd1234)"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Is.EqualTo(
            "No doc with ID 'no-such-doc' exists under docs/ (file name without extension, case-sensitive). Nothing was changed."));
        Assert.That(result.ErrorData.Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.CloseIdNotFound));
    }

    [Test]
    public void Pin_InvalidDocId_Sentence()
    {
        var result = TestCall.Run(() => _tools.ProjectDocTool(reason: "pin validate of an invalid doc id", action: DocAction.validate, docType: DocType.documentation, name: "bad id"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Is.EqualTo(
            "A doc ID is a file name without extension: letters, digits, '_', '.' and '-' only, no path separators or spaces (for example 'plan_foo')."));
        Assert.That(result.ErrorData.Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.InvalidDocId));
    }

    [Test]
    public void Pin_ReadMiss_Sentence()
    {
        var result = TestCall.Run(() => _tools.ProjectDocTool(reason: "pin read of a missing name", action: DocAction.read, docType: DocType.plan, name: "zzz-unrelated.md"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Is.EqualTo(
            "No file matching 'zzz-unrelated' (with or without extension) was found under docType='plan', or anywhere else under docs/. "
            + "No file under docs/ has a name similar to 'zzz-unrelated' (1 file(s) searched)."));
        Assert.That(result.ErrorData.Facts.OfType<ProjectDocListHint>().Select(hint => hint.DocType), Does.Contain("plan"));
    }
}
