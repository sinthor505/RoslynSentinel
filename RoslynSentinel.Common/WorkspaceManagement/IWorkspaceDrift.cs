namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>Tracks external file drift: what changed outside the server, and which changes are its own or acknowledged.</summary>
public interface IWorkspaceDrift
{
    /// <summary>Clears any recorded external-file-change state, acknowledging out-of-band file changes.</summary>
    void ClearExternalFileChanges();
    /// <summary>Clears only the listed entries (matched per PathComparison); all other drift entries stay flagged.</summary>
    void ClearExternalFileChanges(IReadOnlyCollection<string> paths);
    /// <summary>Declares that the server itself just wrote the listed files outside the write chokepoint (for example a child process): baselines their on-disk content and drops them from the drift list so follow-up edits are not treated as external drift. Unrelated drift entries stay flagged.</summary>
    void RegisterOwnWrites(IReadOnlyCollection<string> paths);
    /// <summary>Returns files whose on-disk content diverges from the in-memory workspace.</summary>
    Task<List<string>> GetContentExternalFileChangesAsync(CancellationToken cancellationToken = default);
    /// <summary>Returns paths detected as modified outside the sanctioned write path.</summary>
    List<string> GetExternalFileChanges();
}
