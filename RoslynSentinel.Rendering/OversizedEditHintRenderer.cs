using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="OversizedEditHint"/> into the ways left to land an oversized edit, in this order: the Member calls that
/// fit the content's shape, splitting into smaller calls, then a whole-file write. Never names a tool that is not callable.
/// </summary>
public sealed class OversizedEditHintRenderer : FactRenderer<OversizedEditHint>
{
    /// <summary>Purpose text for the replace call when the content is one member or of unknown shape.</summary>
    public const string ReplaceMemberPurpose = "to replace a whole method, property or constructor; Member has no size limit.";

    /// <summary>Purpose text for the add call when the content holds several members.</summary>
    public const string AddMembersPurpose =
        "to add all the new declarations in one call (newMemberSource holds all of them); Member has no size limit.";

    /// <summary>Purpose text for the replace call when the content holds several members.</summary>
    public const string ReplaceMembersPurpose =
        "to replace the one member named by memberName and add any further declarations after it; use one replace call per existing member.";

    /// <summary>Purpose text for the add call when the content is a whole-file body.</summary>
    public const string AddFileMembersPurpose = "to add all the new members in one call; Member has no size limit.";

    /// <summary>Purpose text for the replace call when the content is a whole-file body.</summary>
    public const string ReplaceFileMemberPurpose =
        "to replace an existing member, with any further new members after it in the same newMemberSource.";

    /// <summary>Caveat for the using lines of a whole-file body; the {0} slot is the snippet tool.</summary>
    public const string UsingLinesCaveat =
        "The new content holds usings or whole type declarations: change the using lines with a small {0} call and send the members as member declarations.";

    /// <summary>Caveat for splitting the edit when another route is listed before it; the {0} slot is the snippet tool.</summary>
    public const string OtherwiseSplitCaveat = "Otherwise split the edit into several smaller {0} calls, one per contiguous region.";

    /// <summary>Caveat for splitting the edit when it is the first route listed; the {0} slot is the snippet tool.</summary>
    public const string SplitCaveat = "Split the edit into several smaller {0} calls, one per contiguous region.";

    /// <summary>Purpose text for the whole-file write.</summary>
    public const string WriteFilePurpose = "only if you are genuinely rewriting most of the file.";

    /// <summary>Caveat when neither Member nor a whole-file write is callable.</summary>
    public const string NoWholeFileWriteCaveat = "No whole-file write tool is available on this server.";

    private const string FilePathPlaceholder = "<filePath>";

    private const string ContainerPlaceholder = "<containing type>";

    private const string MemberPlaceholder = "<memberName>";

    private const string SourcePlaceholder = "<member declarations>";

    private const string ContentPlaceholder = "<content>";

    /// <summary>One sample: several members (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<OversizedEditHint> SampleFacts =>
    [
        new OversizedEditHint(RejectedContentShape.MultipleMembers),
    ];

    /// <summary>Renders the routes for the fact's content shape.</summary>
    /// <param name="fact">The oversized-edit fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(OversizedEditHint fact, RenderContext context)
    {
        var hints = new List<ResponseHint>();

        // The rejecting tool: ReplaceSnippet, or EditSnippets on a surface that offers that one instead.
        var snippetTool = context.IsCallable(ReplaceSnippetCallArgs.ToolName) ? ReplaceSnippetCallArgs.ToolName
            : context.IsCallable(EditSnippetsCallArgs.ToolName) ? EditSnippetsCallArgs.ToolName
            : null;

        var memberCallable = context.IsCallable(MemberCallArgs.ToolName);
        if (memberCallable)
        {
            switch (fact.Shape)
            {
                case RejectedContentShape.MultipleMembers:
                    Add(hints, AddMembers(context, AddMembersPurpose));
                    Add(hints, ReplaceMember(context, ReplaceMembersPurpose));
                    break;
                case RejectedContentShape.FileLevel:
                    if (snippetTool is not null)
                    {
                        hints.Add(new ResponseHint(ResponseHintKind.Caveat, string.Format(UsingLinesCaveat, snippetTool)));
                    }

                    Add(hints, AddMembers(context, AddFileMembersPurpose));
                    Add(hints, ReplaceMember(context, ReplaceFileMemberPurpose));
                    break;
                case RejectedContentShape.Unspecified:
                case RejectedContentShape.SingleMember:
                default:
                    Add(hints, ReplaceMember(context, ReplaceMemberPurpose));
                    break;
            }
        }

        if (snippetTool is not null)
        {
            var split = hints.Count > 0 ? OtherwiseSplitCaveat : SplitCaveat;
            hints.Add(new ResponseHint(ResponseHintKind.Caveat, string.Format(split, snippetTool)));
        }

        var writeFile = CallBuilder.Call(
            context,
            WriteFilePurpose,
            WriteFileCallArgs.Operation(WriteFileOperation.ReplaceFile),
            WriteFileCallArgs.FilePath(FilePathPlaceholder),
            WriteFileCallArgs.Content(ContentPlaceholder));
        if (writeFile is not null)
        {
            hints.Add(writeFile);
        }
        else if (!memberCallable)
        {
            hints.Add(new ResponseHint(ResponseHintKind.Caveat, NoWholeFileWriteCaveat));
        }

        return hints;
    }

    private static void Add(List<ResponseHint> hints, ResponseHint? hint)
    {
        if (hint is not null)
        {
            hints.Add(hint);
        }
    }

    private static ResponseHint? AddMembers(RenderContext context, string purpose) => CallBuilder.Call(
        context,
        purpose,
        MemberCallArgs.Operation(MemberAction.addMember),
        MemberCallArgs.FilePath(FilePathPlaceholder),
        MemberCallArgs.ContainerName(ContainerPlaceholder),
        MemberCallArgs.NewMemberSource(SourcePlaceholder));

    private static ResponseHint? ReplaceMember(RenderContext context, string purpose) => CallBuilder.Call(
        context,
        purpose,
        MemberCallArgs.Operation(MemberAction.replace),
        MemberCallArgs.FilePath(FilePathPlaceholder),
        MemberCallArgs.MemberName(MemberPlaceholder),
        MemberCallArgs.NewMemberSource(SourcePlaceholder));
}
