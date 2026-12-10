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
        var (source, count, cut) = FitSource(member.Source, 1024 + ContentBudget.WireLength(message ?? string.Empty));
        if (cut)
        {
            member = member with { Source = source, IsComplete = false };
        }

        return new MemberSourceViewResult(member, NextStartLine: member.IsComplete ? null : member.StartLine + count)
        {
            OtherData = message is null ? null : [new OtherDataItem("MemberSource", message)]
        };
    }

    /// <summary><paramref name="source"/> cut at a whole line to fit the inline budget, with the number of lines kept.</summary>
    public static (string Source, int LineCount, bool Cut) FitSource(string source, int reservedChars)
    {
        var sourceText = SourceText.From(source);
        var lines = sourceText.Lines.Select(l => sourceText.ToString(l.SpanIncludingLineBreak)).ToList();

        int count = ContentBudget.FitLineCount(lines, reservedChars);
        return count < lines.Count
            ? (string.Concat(lines.Take(count)), count, true)
            : (source, lines.Count, false);
    }
}
