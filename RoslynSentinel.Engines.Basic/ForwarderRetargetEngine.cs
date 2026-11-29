using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RoslynSentinel.Engines.Basic;

public sealed class ForwarderRetargetEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public ForwarderRetargetEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public Task<ForwarderRetargetResult> RetargetAsync(FilePathWrapper filePath, string className, IReadOnlyList<string>? memberNames, Dictionary<string, string>? callSiteFixups, IReadOnlyDictionary<string, string>? introduceInitializers, bool removeForwarders, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException(); // TODO implement (Step 11)
    }
}
