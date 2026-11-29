using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Basic;

public sealed record CleanupResult(Solution Solution, IReadOnlyList<ForwarderDisposition> Forwarders, IReadOnlyList<RemovedHolderField> RemovedHolderFields);

public static class ForwarderCleanup
{
    public static Task<CleanupResult> RunAsync(Solution solutionAfterRetarget, IWorkspaceManager workspaceManager, FilePathWrapper oldClassFile, string className, IReadOnlyList<string>? memberNames, IReadOnlyCollection<FilePathWrapper> touchedFiles, bool removeForwarders, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 10)
    }
}
