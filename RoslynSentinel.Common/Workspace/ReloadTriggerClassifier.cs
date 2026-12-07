namespace RoslynSentinel.Common;

// TODO: ClassifyReloadTrigger and RequiresFullReload hand-enumerate the same structural-extension rules; share one predicate
internal static class ReloadTriggerClassifier
{
    internal static WorkspaceReloadTriggerKind ClassifyReloadTrigger(IReadOnlyList<string> changes, bool watcherErrored, bool overflowed, out string? triggerFile)
    {
        if (watcherErrored)
        {
            triggerFile = null;
            return WorkspaceReloadTriggerKind.WatcherError;
        }

        if (overflowed)
        {
            triggerFile = null;
            return WorkspaceReloadTriggerKind.WatcherOverflow;
        }

        foreach (var path in changes)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".sln" or ".slnx")
            {
                triggerFile = Path.GetFileName(path);
                return WorkspaceReloadTriggerKind.SolutionFileChange;
            }
        }

        foreach (var path in changes)
        {
            if (string.Equals(Path.GetExtension(path), ".csproj", StringComparison.OrdinalIgnoreCase) || WorkspaceStaleText.IsBuildConfigFile(path))
            {
                triggerFile = Path.GetFileName(path);
                return WorkspaceReloadTriggerKind.ProjectFileChange;
            }
        }

        triggerFile = changes.Count > 0 ? Path.GetFileName(changes[0]) : null;
        return WorkspaceReloadTriggerKind.SourceFileChange;
    }

    // True when a change set needs a full solution reload: a .sln/.slnx, a .csproj, or a build config file (.props/.targets)
    // that can change any project's evaluation. A changed .csproj cannot be reopened per project (OpenProjectAsync throws
    // "already part of the workspace"), and the full reload also refreshes the structural file hashes.
    internal static bool RequiresFullReload(IEnumerable<string> changes)
    {
        foreach (var path in changes)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is (".sln" or ".slnx") || ext == ".csproj" || WorkspaceStaleText.IsBuildConfigFile(path))
            {
                return true;
            }
        }

        return false;
    }
}
