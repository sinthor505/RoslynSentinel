using RoslynSentinel.Common.Paths;
using RoslynSentinel.Services.Core.Vocabulary;

namespace RoslynSentinel.Services.Core.Data;

/// <summary>
/// Single matching line returned by search_solution_text. <c>Column</c> and <c>MatchedAs</c> describe the leftmost match on
/// the line (literal before regex at one position). Both are still set but are kept off the wire; removing the
/// <c>JsonIgnore</c> attributes restores them.
/// </summary>
public record TextSearchMatch(FilePathWrapper FilePath, int Line, [property: System.Text.Json.Serialization.JsonIgnore] int Column, string Preview, [property: System.Text.Json.Serialization.JsonIgnore] MatchKind MatchedAs, string? EnclosingMember = null, IReadOnlyList<string>? ContextBefore = null, IReadOnlyList<string>? ContextAfter = null);
