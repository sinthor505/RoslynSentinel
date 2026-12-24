using RoslynSentinel.Common.Paths;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Support;

public record BestInsertionResult : IOperationSuccess
{
    public FilePathWrapper FilePath
    {
        get; init;
    }
    public string ContainerName
    {
        get; init;
    }
    public string MemberKind
    {
        get; init;
    }
    public int InsertBeforeLine
    {
        get; init;
    }
    public string Reason
    {
        get; init;
    } = string.Empty;

    public BestInsertionResult(FilePathWrapper filePath, string containerName, string memberKind, int insertBeforeLine, string reason)
    {
        this.FilePath = filePath;
        this.ContainerName = containerName;
        this.MemberKind = memberKind;
        this.InsertBeforeLine = insertBeforeLine;
        this.Reason = reason;
    }
}
