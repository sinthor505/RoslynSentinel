using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RoslynSentinel.Engines.Basic.SignatureEdit;

/// <summary>
/// One slot of a planned call-site argument list: carries the argument at <c>SrcIndex</c> of the current list, or inserts <c>Literal</c> (SrcIndex -1);
/// <c>Name</c> is the parameter name the argument is written under, or null for a positional one.
/// </summary>
internal sealed record PlanArgument(int SrcIndex, ExpressionSyntax? Literal, string? Name);
