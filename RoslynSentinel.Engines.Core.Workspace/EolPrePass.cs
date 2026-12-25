using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// Behaviour helper for the write chokepoint: resolves the EOL style for a file and computes the bytes to write
/// per change. Holds the per-instance mode override. Nothing is written here.
/// </summary>
internal sealed class EolPrePass
{
    private readonly ILogger _logger;

    private readonly IFileSystem _fileSystem;

    public EolPrePass(ILogger logger, IFileSystem? fileSystem = null)
    {
        _logger = logger;
        _fileSystem = fileSystem ?? DiskFileSystem.Instance;
    }

    /// <summary>Per-instance EOL mode override; the effective mode is this, else <see cref="EolPolicyOptions.Mode"/>. Lets tests pick a mode without touching the static.</summary>
    public EolMode? ModeOverride { get; set; }

    /// <summary>Resolves the EOL style for a file from the effective mode, the pre-image text and .editorconfig.</summary>
    public string ResolveEol(string filePath, string? preImageText)
    {
        return EolResolver.Resolve(ModeOverride ?? EolPolicyOptions.Mode, preImageText, EditorConfigEolReader.Read(filePath, _fileSystem));
    }

    // Resolver-based EOL pre-pass for ApplyProposedChangesAsync (plan_eol_policy_and_write_chokepoint.md step 5).
    // For every change: computes the bytes to write (whole-file conversion to the resolved target), and records an
    // attribution finding when the pre-image was itself not in the resolved style (it was written outside the
    // chokepoint). The finding is a record, never a refusal. Refusal is non-null only when the converted content is not
    // a single line-ending style; RefusalFile names the offending file. Nothing is written here.
    public EolPrePassResult ComputeEolPrePass(
        IReadOnlyDictionary<FilePathWrapper, string> changes,
        IReadOnlyDictionary<string, string?> preImages,
        bool exactRestore,
        string? operationLabel,
        bool verbatim = false)
    {
        var mode = ModeOverride ?? EolPolicyOptions.Mode;
        var contentsToWrite = new Dictionary<string, string>();
        var findings = new List<OtherDataItem>();

        foreach (var change in changes)
        {
            string filePath = change.Key;
            var editorConfigEol = EditorConfigEolReader.Read(filePath, _fileSystem);
            preImages.TryGetValue(filePath, out var pre);

            if (!EolWritePolicy.TryComputeContentToWrite(mode, filePath, pre, change.Value, editorConfigEol, exactRestore, out var contentToWrite, out var refusalMessage, verbatim))
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("{Message}", refusalMessage);
                }

                return new EolPrePassResult(contentsToWrite, findings, refusalMessage ?? $"EOL change refused for '{filePath}'.", filePath);
            }

            contentsToWrite[filePath] = contentToWrite;

            // A verbatim write keeps the text as given, so a differing pre-image style is not an attribution concern either.
            if (exactRestore || verbatim || pre is null)
            {
                continue;
            }

            var preCounts = EolChangeGuard.Count(pre);
            if (preCounts.Total > 0 && (!preCounts.IsSingleStyle || preCounts.DominantTerminator != ResolveEol(filePath, pre)))
            {
                var message = $"pre-image of '{filePath}' was written outside the chokepoint (line endings: {preCounts.Describe()}); caller: {operationLabel ?? "unknown caller"}";
                findings.Add(new OtherDataItem("WriteChokepoint", message, FindingSeverity.Caution));
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    _logger.LogWarning("{Message}", message);
                }
            }
        }

        return new EolPrePassResult(contentsToWrite, findings, null, null);
    }
}
