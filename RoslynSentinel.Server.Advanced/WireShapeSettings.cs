using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Per-host override of the <c>--wire-shape</c> startup setting; nothing registers it in production.
/// </summary>
public sealed record WireShapeSettings(WireShapeKind Shape);
