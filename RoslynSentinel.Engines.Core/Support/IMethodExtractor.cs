using System.Threading;
using System.Threading.Tasks;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Safe method extraction over a source file, returning the updated content or a typed failure.</summary>
public interface IMethodExtractor
{
    Task<MsAugmentResult> ExtractMethodSafeAsync(FilePathWrapper filePath, string newMethodName, string contextSnippet, string? lineBefore = null, string? lineAfter = null, bool extractEntireBody = false, string bodyNameParameter = "contextSnippet", CancellationToken cancellationToken = default);
}
