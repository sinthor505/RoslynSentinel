using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>One target path that another agent wrote after the caller's operation started, with that writer's attribution.</summary>
internal sealed record ForeignWrite(string Path, EditAttribution Writer);
