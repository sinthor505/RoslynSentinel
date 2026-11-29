using System.Collections.ObjectModel;

namespace RoslynSentinel.Tests.Battery.Basic;

/// <summary>
/// The environment every git child spawned by a test gets so it can never stop to ask a question: no terminal credential prompt and no
/// Git Credential Manager dialog. One constant for all git-spawning test projects; a helper applies it to its child's environment and then
/// adds its own variables.
/// </summary>
public static class GitTestEnvironment
{
    /// <summary>GIT_TERMINAL_PROMPT=0 and GCM_INTERACTIVE=never.</summary>
    public static IReadOnlyDictionary<string, string?> NonInteractive { get; } = new ReadOnlyDictionary<string, string?>(
        new Dictionary<string, string?>
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GCM_INTERACTIVE"] = "never",
        });
}
