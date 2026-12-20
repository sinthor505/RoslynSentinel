using System.Collections.Generic;
using RoslynSentinel.Common;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>Renders <see cref="ExistingFileEditHint"/> into the calls that change the existing file.</summary>
public sealed class ExistingFileEditHintRenderer : FactRenderer<ExistingFileEditHint>
{
    /// <summary>Purpose text for the Member call.</summary>
    public const string MemberPurpose = "to replace a whole member of the existing file.";

    /// <summary>Purpose text for the ReplaceSnippet call.</summary>
    public const string ReplaceSnippetPurpose = "to change a block of text in the existing file.";

    /// <summary>Purpose text for the EditSnippets call; the {0} slot is the file path.</summary>
    public const string EditSnippetsPurpose =
        "with one edits item holding filePath {0}, oldContent and newContent, to change a block of text in the existing file.";

    private const string MemberPlaceholder = "<memberName>";

    private const string SourcePlaceholder = "<member declaration>";

    private const string OldContentPlaceholder = "<oldContent>";

    private const string NewContentPlaceholder = "<newContent>";

    /// <summary>One sample: a file (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<ExistingFileEditHint> SampleFacts =>
    [
        new ExistingFileEditHint("Sample.cs"),
    ];

    /// <summary>Renders the Member call (C# files only) and the snippet call; each only when its tool is callable.</summary>
    /// <param name="fact">The existing-file fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(ExistingFileEditHint fact, RenderContext context)
    {
        var hints = new List<ResponseHint>();
        if (fact.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            && CallBuilder.Call(
                context,
                MemberPurpose,
                MemberCallArgs.Operation(MemberAction.replace),
                MemberCallArgs.FilePath(fact.FilePath),
                MemberCallArgs.MemberName(MemberPlaceholder),
                MemberCallArgs.NewMemberSource(SourcePlaceholder)) is { } member)
        {
            hints.Add(member);
        }

        // TODO: whether the snippet tools edit a non-.cs file is unverified; a whole-file write may be the only route there.
        var snippet = CallBuilder.Call(
            context,
            ReplaceSnippetPurpose,
            ReplaceSnippetCallArgs.Action(ProposedChangeAction.apply),
            ReplaceSnippetCallArgs.FilePath(fact.FilePath),
            ReplaceSnippetCallArgs.OldContent(OldContentPlaceholder),
            ReplaceSnippetCallArgs.NewContent(NewContentPlaceholder))
            ?? CallBuilder.Call(
                context,
                string.Format(EditSnippetsPurpose, fact.FilePath),
                EditSnippetsCallArgs.Action(ProposedChangeAction.apply));
        if (snippet is not null)
        {
            hints.Add(snippet);
        }

        return hints;
    }
}
