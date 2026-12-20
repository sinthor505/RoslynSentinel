namespace RoslynSentinel.Common.EngineHints;

/// <summary>Which async migration advice applies.</summary>
public enum AsyncMigrationHintKey
{
    /// <summary>An async method that already exists takes no CancellationToken; adding one to it is the next step.</summary>
    AddCancellationToken,
}

/// <summary>
/// An engine fact: the next step of an async migration. The Rendering layer renders it; the fact itself carries no wording
/// and names no tool.
/// </summary>
/// <param name="Key">Which advice applies.</param>
/// <param name="ChangeId">The change the advice is about; null when it is not about a change.</param>
/// <param name="MinScore">The minimum candidate score the advice is about; null when it is not about a score.</param>
/// <param name="FilePath">The file that holds the method; null when not known.</param>
/// <param name="MethodName">The method the advice is about; null when not known.</param>
public sealed record AsyncMigrationHint(
    AsyncMigrationHintKey Key,
    string? ChangeId = null,
    int? MinScore = null,
    string? FilePath = null,
    string? MethodName = null) : IEngineHint;
