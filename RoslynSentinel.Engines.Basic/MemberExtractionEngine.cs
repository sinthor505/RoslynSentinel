using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

public class MemberExtractionEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public MemberExtractionEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    public Task<MemberExtractionResult> ExtractAsync(FilePathWrapper filePath, string className, IReadOnlyList<string> methodNames, string targetClassName, ExtractionErrorPolicy errorPolicy, CancellationToken cancellationToken = default)
    {
        throw new NotImplementedException(); // TODO implement (Step 11)
    }
}
