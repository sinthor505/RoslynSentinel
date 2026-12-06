namespace RoslynSentinel.Server.Advanced;

/// <summary>
/// Per-host override of the <c>--echo-tool-args</c> startup setting; nothing registers it in production.
/// </summary>
public sealed record ToolCallEchoSettings(bool Enabled);
