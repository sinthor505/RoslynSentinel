namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Wire-shape input for one entry in <c>ChangeSignatureTool</c>'s <c>parameters</c> array. Flat and
/// nullable-field-based (rather than a polymorphic/discriminated-union shape) so the emitted MCP
/// JSON schema stays a plain object schema an agent can construct directly: pass
/// <paramref name = "OriginalIndex"/> alone to keep an existing parameter at this new position, or
/// omit it and pass <paramref name = "Name"/>/<paramref name = "Type"/>/<paramref name = "DefaultValue"/>
/// to insert a brand-new parameter here (its default value is also the literal fill-in argument
/// inserted at every existing call site).
/// </summary>
public sealed record ChangeSignatureParameterInput(int? OriginalIndex = null, string? Name = null, string? Type = null, string? DefaultValue = null);
