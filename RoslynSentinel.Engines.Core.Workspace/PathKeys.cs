using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Workspace;

internal static class PathKeys
{
    // Builds a FilePathWrapper used only as a dictionary/set key. A key-only wrapper never reads Validated,
    // so it is constructed validated: true. The implicit string -> FilePathWrapper conversion runs
    // File.Exists (to compute Validated), so it must not be used in loops or on the watcher thread.
    internal static FilePathWrapper Of(string path) => new(path, validated: true);
}
