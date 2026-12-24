using System.Text.Json.Serialization;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>ChangeSignature's result: the write summary plus what a parameter rename reports.</summary>
public sealed record ChangeSignatureView : AppliedChangeSummary
{
    public ChangeSignatureView(AppliedChangeSummary original) : base(original)
    {
    }

    /// <summary>The related declarations whose parameters were renamed or skipped. Null, and so omitted, when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ParameterCounterpart>? Counterparts { get; init; }

    /// <summary>Leftover mentions, one entry per renamed old name that still appears. Null, and so omitted, when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RenamedParameterMentions>? ResidualMentions { get; init; }
}

/// <summary>The places that still mention one renamed parameter's old name.</summary>
public sealed record RenamedParameterMentions(string OldName, string Note, ResidualMentionsView Mentions);
