using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>Builds the member-read result shared by ReadFile(memberName) and Member(view): cuts the source at a whole
/// line when over the inline budget and names the file line to continue at.</summary>
internal static class MemberSourcePaging
{
    /// <summary><paramref name="member"/> as one page. NextStartLine is set when the budget cuts the source here or the
    /// engine's line cap already did; Member.EndLine stays the member's real last line. A single line over the budget
    /// is not cut; the result marshaller pages it.</summary>
    public static MemberSourceViewResult ToViewResult(SymbolNavigationEngine.MemberSourceInfo member, string? message)
    {
        var sourceText = SourceText.From(member.Source);
        var lines = sourceText.Lines.Select(l => sourceText.ToString(l.SpanIncludingLineBreak)).ToList();

        int reservedChars = 1024 + ContentBudget.WireLength(message ?? string.Empty);
        int count = ContentBudget.FitLineCount(lines, reservedChars);
        if (count < lines.Count)
        {
            member = member with { Source = string.Concat(lines.Take(count)), IsComplete = false };
        }

        return new MemberSourceViewResult(member, NextStartLine: member.IsComplete ? null : member.StartLine + count)
        {
            OtherData = message is null ? null : [new OtherDataItem("MemberSource", message)]
        };
    }
}
