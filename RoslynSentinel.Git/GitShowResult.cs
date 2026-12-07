namespace RoslynSentinel.Git;

public record GitShowResult : GitResult
{
    public string Hash { get; set; } = "";
    public string Author { get; set; } = "";
    public string Date { get; set; } = "";
    public string Message { get; set; } = "";
    public string Diff { get; set; } = "";

    /// <summary>File text for a &lt;rev&gt;:&lt;path&gt; target; null for a commit target.</summary>
    public string? Content { get; set; }
    public int FilesChanged
    {
        get; set;
    }

    public string? Warning
    {
        get; set;
    }
}
