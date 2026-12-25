using System.Collections.Generic;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Rendering;

/// <summary>
/// Renders <see cref="NoTypeLeftHint"/> into the calls that do what an emptying edit may have meant: delete the file, remove
/// one type, or replace the whole file.
/// </summary>
public sealed class NoTypeLeftHintRenderer : FactRenderer<NoTypeLeftHint>
{
    /// <summary>Purpose text for deleting the file.</summary>
    public const string DeletePurpose = "to delete the whole file, including the types it declares.";

    /// <summary>Purpose text for removing one type; the {0} slot is the type name.</summary>
    public const string RemoveTypePurpose = "to remove {0} only.";

    /// <summary>Purpose text for replacing the whole file.</summary>
    public const string ReplaceFilePurpose = "to replace the whole file.";

    private const string ContentPlaceholder = "<content>";

    /// <summary>One sample: a file with one type (a key-less fact takes exactly one sample).</summary>
    protected override IReadOnlyList<NoTypeLeftHint> SampleFacts =>
    [
        new NoTypeLeftHint("Sample.cs", ["Sample"]),
    ];

    /// <summary>Renders DeleteFile, one Member removal per type, then WriteFile; each only when its tool is callable.</summary>
    /// <param name="fact">The no-type-left fact to render.</param>
    /// <param name="context">Per-call render inputs.</param>
    protected override IReadOnlyList<ResponseHint> Render(NoTypeLeftHint fact, RenderContext context)
    {
        var hints = new List<ResponseHint>();
        if (CallBuilder.Call(context, DeletePurpose, DeleteFileCallArgs.FilePath(fact.FilePath)) is { } delete)
        {
            hints.Add(delete);
        }

        foreach (var name in fact.TypeNames)
        {
            // preferredTarget: a type with a constructor shares its name, and a removal without it is ambiguous.
            if (CallBuilder.Call(
                context,
                string.Format(RemoveTypePurpose, name),
                MemberCallArgs.Operation(MemberAction.remove),
                MemberCallArgs.FilePath(fact.FilePath),
                MemberCallArgs.MemberName(name),
                MemberCallArgs.PreferredTarget(PreferredTarget.@class)) is { } remove)
            {
                hints.Add(remove);
            }
        }

        if (CallBuilder.Call(
            context,
            ReplaceFilePurpose,
            WriteFileCallArgs.Operation(WriteFileOperation.ReplaceFile),
            WriteFileCallArgs.FilePath(fact.FilePath),
            WriteFileCallArgs.Content(ContentPlaceholder)) is { } write)
        {
            hints.Add(write);
        }

        return hints;
    }
}
