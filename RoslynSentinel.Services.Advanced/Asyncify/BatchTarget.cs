namespace RoslynSentinel.Services.Advanced.Asyncify;

/// <summary>One unit of batch work: a file path plus an optional method-name filter (null = whole file).</summary>
public class BatchTarget
{
    public string FilePath
    {
        get;
        set => field = RoslynSentinel.Common.Paths.FilePathWrapper.NormalizeWirePath(value ?? "");
    } = "";
    public string[]? MethodNames
    {
        get; set;
    }
}
