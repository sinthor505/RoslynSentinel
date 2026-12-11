using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

public static class ChangeSignatureRenameStage
{
    public static Task<ParameterRenameStageResult> ApplyAsync(ChangeSignatureTarget target, IReadOnlyList<ParameterRename> renames, IReadOnlySet<int> removedIndexes, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 9)
    }

    public static Task<ComposedSignatureChange> ComposeAsync(Solution committed, RenamedSignatureRequest request, DocumentChangeSet? engineChanges, IReadOnlyCollection<string> newNames, string? solutionRoot, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 9)
    }
}
