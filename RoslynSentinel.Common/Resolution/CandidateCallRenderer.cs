using System.Text.Json;

namespace RoslynSentinel.Common.Resolution;

/// <summary>The parameter of each tool that names its target.</summary>
public static class TargetNameParameters
{
    /// <summary>The name parameter of <paramref name="toolName"/>, or null when it has none.</summary>
    public static string? For(string toolName)
    {
        throw new NotImplementedException(); // TODO: implement (Step 6)
    }
}

/// <summary>Renders candidate rows and automatic picks as exact retry calls built from the original arguments.</summary>
public static class CandidateCallRenderer
{
    /// <summary>Returns <paramref name="row"/> with its wire fields filled for <paramref name="toolName"/>.</summary>
    public static AmbiguousCandidate RenderRow(AmbiguousCandidate row, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        throw new NotImplementedException(); // TODO: implement (Step 6)
    }

    /// <summary>The note for an automatic pick, with a call per alternative; null when there is nothing to say.</summary>
    public static OtherDataItem? RenderSelectionNote(SelectionFact fact, string toolName, IReadOnlyDictionary<string, JsonElement>? originalArguments)
    {
        throw new NotImplementedException(); // TODO: implement (Step 7)
    }
}
