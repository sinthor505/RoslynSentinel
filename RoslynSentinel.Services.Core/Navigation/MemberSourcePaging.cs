using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;

namespace RoslynSentinel.Services.Core.Navigation;

/// <summary>Builds the member-read result shared by ReadFile(memberName) and Member(view): cuts the source at a whole
/// line when over the inline budget and names the file line to continue at.</summary>
public static class MemberSourcePaging
{
    /// <summary><paramref name="member"/> as one page. NextStartLine is set when the budget cuts the source here or the
    /// engine's line cap already did, together with Member.ReturnedStartLine/ReturnedEndLine; Member.MemberEndLine stays
    /// the member's real last line. A first line over the budget is returned alone with
    /// <see cref="ReadNotice.LineExceedsBudget"/>.</summary>
    public static MemberSourceViewResult ToViewResult(SymbolNavigationEngine.MemberSourceInfo member, string? message, string filePath)
    {
        var (source, count, cut, longLine) = FitSource(member.Source, 1024 + ContentBudget.WireLength(message ?? string.Empty));
        if (cut)
        {
            member = member with { Source = source, IsComplete = false };
        }

        int? nextStartLine = null;
        if (!member.IsComplete)
        {
            member = member with { ReturnedStartLine = member.MemberStartLine, ReturnedEndLine = member.MemberStartLine + count - 1 };
            nextStartLine = member.MemberStartLine + count;
        }

        // A snippet or adjacent line that picked the constructor does not match the type, so the retry drops them.
        RetryInputsHint? readTheType = member.IsConstructorForTypeName
            ? new RetryInputsHint(new Dictionary<string, string> { ["preferredTarget"] = "class" }, ["contextSnippet", "lineBefore", "lineAfter"])
            : null;
        RetryInputsHint? readTheLocal = member.ShadowedLocalContainer is { } container
            ? new RetryInputsHint(new Dictionary<string, string> { ["containerName"] = container }, ["contextSnippet", "lineBefore", "lineAfter"])
            : null;
        List<OtherDataItem> notes = message is null ? [] : [new OtherDataItem("MemberSource", message) { Fact = readTheType ?? readTheLocal }];
        if (longLine)
        {
            notes.Add(LongLineItem(filePath, member.MemberStartLine, nextStartLine, member.MemberEndLine));
        }

        return new MemberSourceViewResult(member, NextStartLine: nextStartLine, Notice: longLine ? ReadNotice.LineExceedsBudget : null)
        {
            OtherData = notes.Count > 0 ? notes : null,
            Selection = member.Selection
        };
    }

    /// <summary>The hint for a line that is longer than one response holds and was returned alone.</summary>
    /// <param name="filePath">The file that holds the line.</param>
    /// <param name="line">The 1-based file line.</param>
    /// <param name="nextStartLine">The line to continue at, or null when nothing follows.</param>
    /// <param name="endLine">The last line of the requested span, or null for the end of the file.</param>
    public static OtherDataItem LongLineItem(string filePath, int line, int? nextStartLine, int? endLine)
    {
        var message = $"Line {line} is longer than one response holds, so it is returned alone. "
            + "When the result carries a largeResult.resultId, that line is paged under it.";
        ReadTargetHint? continuation = null;
        if (nextStartLine is { } next)
        {
            continuation = new ReadTargetHint(filePath, StartLine: next, EndLine: endLine);
        }

        return new OtherDataItem(nameof(ReadNotice.LineExceedsBudget), message) { Fact = continuation };
    }

    /// <summary><paramref name="source"/> cut at a whole line to fit the inline budget, with the number of lines kept
    /// and whether the first line alone is over the budget.</summary>
    public static (string Source, int LineCount, bool Cut, bool LongLine) FitSource(string source, int reservedChars)
    {
        var sourceText = SourceText.From(source);
        var lines = sourceText.Lines.Select(l => sourceText.ToString(l.SpanIncludingLineBreak)).ToList();

        int count = ContentBudget.FitLineCount(lines, reservedChars, out bool longLine);
        return count < lines.Count
            ? (string.Concat(lines.Take(count)), count, true, longLine)
            : (source, lines.Count, false, longLine);
    }
}
