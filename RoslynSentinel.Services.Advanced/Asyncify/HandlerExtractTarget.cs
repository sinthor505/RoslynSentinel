namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>One target in a <c>handler_extract</c> call.</summary>
public class HandlerExtractTarget
{
    // Wire type is string, not FilePathWrapper: a FilePathWrapper-typed property on a class used as a
    // List<T> tool parameter makes JsonSchemaExporter emit an unrepresentable `true` schema
    // node for this property (same root cause as ApplyDiff's Dictionary<FilePathWrapper,...> fix),
    // which LM Studio's grammar converter rejects with "Unrecognized schema: true".
    /// <summary>Absolute path of the .cs file containing the code to extract.</summary>
    public string FilePath { get; set; } = "";
    /// <summary>Valid C# identifier for the new extracted method.</summary>
    public string NewMethodName { get; set; } = "";
    /// <summary>A short unique code snippet that identifies the block of statements to extract.</summary>
    public string ContextSnippet { get; set; } = "";
    /// <summary>Optional line immediately before the snippet for disambiguation.</summary>
    public string? LineBefore
    {
        get; set;
    }
    /// <summary>Optional line immediately after the snippet for disambiguation.</summary>
    public string? LineAfter
    {
        get; set;
    }
    /// <summary>
    /// When <c>true</c>, <see cref="ContextSnippet"/> is the name of the source method
    /// whose entire body is extracted. <see cref="LineBefore"/> and <see cref="LineAfter"/>
    /// are ignored. Mutually exclusive with providing a code snippet.
    /// </summary>
    public bool ExtractEntireBody { get; set; } = false;
}
