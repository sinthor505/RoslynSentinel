using System.Collections.Concurrent;
using System.Text;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Tests.Fakes;

/// <summary>
/// A file system held in memory: the injected solution's documents (read on demand) plus what was written or deleted since.
/// Only .editorconfig files fall through to the real disk, read-only.
/// </summary>
public sealed class InMemoryFileSystem : IFileSystem
{
    private sealed record Entry(string Text, bool HasBom, DateTime LastWriteUtc);

    // A null value is a remembered delete.
    private readonly ConcurrentDictionary<string, Entry?> _files = new(PathComparison.Comparer);

    private Solution? _seed;

    public bool FileExists(string path) => Find(path) is not null;

    public Task<string> ReadAllTextAsync(FilePathWrapper path, CancellationToken cancellationToken) => Task.FromResult(ReadAllTextShared(path));

    /// <summary>Called before every <see cref="ReadAllTextIfExistsAsync"/> (the write chokepoint's pre-image read), so a test can cancel at that point.</summary>
    public Action<string>? BeforeRead { get; set; }

    /// <summary>Called before every write and delete, so a test can cancel or throw at a known file.</summary>
    public Action<string>? BeforeChange { get; set; }

    public Task<string?> ReadAllTextIfExistsAsync(FilePathWrapper path, CancellationToken cancellationToken)
    {
        BeforeRead?.Invoke(path);
        return Task.FromResult(Find(path)?.Text);
    }

    public Task<string> ReadAllTextUnlockedAsync(string path, CancellationToken cancellationToken) => Task.FromResult(ReadAllTextShared(path));

    public string ReadAllTextShared(string path) => Find(path)?.Text ?? throw new FileNotFoundException("No such in-memory file.", path);

    public bool HasUtf8Bom(string path) => Find(path)?.HasBom ?? false;

    // A missing file and a seeded, never written document both report DateTime.MinValue.
    public DateTime GetLastWriteTimeUtc(string path) => Find(path)?.LastWriteUtc ?? DateTime.MinValue;

    public Task WriteAllTextAsync(FilePathWrapper path, string content, Encoding? encoding, CancellationToken cancellationToken)
    {
        BeforeChange?.Invoke(path);
        // Like the disk file system, a cancelled token stops the write.
        cancellationToken.ThrowIfCancellationRequested();
        // A read of the written bytes drops one byte-order mark, whether the encoder or the text supplied it.
        var startsWithMark = content.Length > 0 && content[0] == '\uFEFF';
        var emitsMark = encoding is not null && encoding.GetPreamble().Length > 0;
        _files[path] = new Entry(startsWithMark ? content[1..] : content, startsWithMark || emitsMark, DateTime.UtcNow);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(FilePathWrapper path, CancellationToken cancellationToken)
    {
        BeforeChange?.Invoke(path);
        cancellationToken.ThrowIfCancellationRequested();
        _files[path] = null;
        return Task.CompletedTask;
    }

    public string? WriteLockRoot(string? solutionRoot) => null;

    public bool OnSolutionInjected(Solution solution)
    {
        _files.Clear();
        _seed = solution;
        return true;
    }

    private Entry? Find(string path)
    {
        if (_files.TryGetValue(path, out var entry))
        {
            return entry;
        }

        var documentId = _seed?.GetDocumentIdsWithFilePath(path).FirstOrDefault();
        if (documentId is not null)
        {
            var document = _seed!.GetDocument(documentId)
                ?? _seed.GetAdditionalDocument(documentId)
                ?? _seed.GetAnalyzerConfigDocument(documentId);
            if (document is not null)
            {
                var text = document.GetTextAsync().GetAwaiter().GetResult().ToString();
                return _files.GetOrAdd(path, new Entry(text, false, DateTime.MinValue));
            }
        }

        // Tests place real .editorconfig files next to their in-memory documents.
        return Path.GetFileName(path).Equals(".editorconfig", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
            ? new Entry(File.ReadAllText(path), false, File.GetLastWriteTimeUtc(path))
            : null;
    }
}
