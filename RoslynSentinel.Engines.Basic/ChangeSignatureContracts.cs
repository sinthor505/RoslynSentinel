using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Basic;

public sealed record ParameterRename(int OriginalIndex, string NewName);

public sealed record ChangeSignatureTarget(Solution Solution, IMethodSymbol Symbol, string DocCommentId, bool IsConstructor, IReadOnlyList<MethodParameterInfo> Parameters) : IOperationSuccess;

/// <summary><c>OldNames</c> covers renamed parameters and removed ones the stage moved to a placeholder.</summary>
public sealed record RenamedSignatureRequest(Solution Solution, string TargetDocCommentId, IReadOnlyDictionary<int, string> OldNames);

public sealed record ParameterRenameStageResult(RenamedSignatureRequest? Request, IReadOnlyList<ParameterCounterpart> Counterparts, string? Error);

public sealed record RenameMentions(string OldName, IReadOnlyList<ResidualMention> Mentions);

public sealed record ComposedSignatureChange(DocumentChangeSet Changes, IReadOnlyList<RenameMentions> Mentions);

public sealed record ChangedDeclaration(IMethodSymbol Symbol, ParameterListSyntax NewParameterList, string DeclarationPath);
