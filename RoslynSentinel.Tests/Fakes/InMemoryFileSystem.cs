using System.Collections.Concurrent;
using System.Text;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Tests.Fakes;

/// <summary>
/// A file system held in memory: the injected solution's documents (read on demand) plus what was written or deleted since.
/// Only .editorconfig files fall through to the real disk, read-only, unless <see cref="ReadThroughToDisk"/> is set.
/// </summary>
public sealed class InMemoryFileSystem : IFileSystem
{
    private sealed record Entry(string Text, bool HasBom, DateTime LastWriteUtc);

    // A null value is a remembered delete.
    private readonly ConcurrentDictionary<string, Entry?> _files = new(PathComparison.Comparer);

    // Directories created, or left behind by a delete; a directory holding a file exists without an entry.
    private readonly ConcurrentDictionary<string, bool> _directories = new(PathComparison.Comparer);

    private Solution? _seed;

    /// <summary>
    /// For a test that puts files on the real disk: a file this system holds no state for (not seeded, written or deleted) is read
    /// from disk. File reads only; directory members stay in memory and nothing is ever written to disk.
    /// </summary>
    public bool ReadThroughToDisk { get; set; }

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
        // Like a disk, deleting a file leaves its folders.
        if (Find(path) is not null && Path.GetDirectoryName((string)path) is { } parent)
        {
            CreateDirectory(parent);
        }

        _files[path] = null;
        return Task.CompletedTask;
    }

    public bool DirectoryExists(string path)
    {
        var directory = Path.TrimEndingDirectorySeparator(path);
        return _directories.ContainsKey(directory) || FilePaths().Any(file => IsUnder(file, directory));
    }

    public void CreateDirectory(string path)
    {
        for (var directory = Path.TrimEndingDirectorySeparator(path); !string.IsNullOrEmpty(directory); directory = Path.GetDirectoryName(directory))
        {
            _directories[directory] = true;
        }
    }

    public IEnumerable<string> EnumerateFileSystemEntries(string path)
    {
        var directory = Path.TrimEndingDirectorySeparator(path);
        if (!DirectoryExists(directory))
        {
            throw new DirectoryNotFoundException($"No such in-memory directory: {path}");
        }

        return FilePaths()
            .Concat(_directories.Keys)
            .Where(entry => IsUnder(entry, directory))
            .Select(entry => Path.Combine(directory, entry[(directory.Length + 1)..].Split(Path.DirectorySeparatorChar)[0]))
            .Distinct(PathComparison.Comparer)
            .ToList();
    }

    public void DeleteEmptyDirectory(string path)
    {
        if (EnumerateFileSystemEntries(path).Any())
        {
            throw new IOException($"The in-memory directory is not empty: {path}");
        }

        _directories.TryRemove(Path.TrimEndingDirectorySeparator(path), out _);
    }

    public Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
    {
        // The stored text of a disk file is decoded, so binary and non-UTF-8 content has to come from the disk itself.
        if (ReadThroughToDisk && !_files.ContainsKey(path) && _seed?.GetDocumentIdsWithFilePath(path).Any() != true && File.Exists(path))
        {
            return File.ReadAllBytesAsync(path, cancellationToken);
        }

        var entry = Find(path) ?? throw new FileNotFoundException("No such in-memory file.", path);
        byte[] preamble = entry.HasBom ? Encoding.UTF8.GetPreamble() : [];
        return Task.FromResult<byte[]>([.. preamble, .. Encoding.UTF8.GetBytes(entry.Text)]);
    }

    private static bool IsUnder(string path, string directory) =>
        path.Length > directory.Length + 1 && path[directory.Length] == Path.DirectorySeparatorChar
        && path.StartsWith(directory, StringComparison.OrdinalIgnoreCase);

    // Every file that exists: what was written, and the seeded documents not touched since.
    private IEnumerable<string> FilePaths()
    {
        var written = _files.Where(pair => pair.Value is not null).Select(pair => pair.Key);
        var seeded = (_seed?.Projects ?? [])
            .SelectMany(project => project.Documents.Concat<TextDocument>(project.AdditionalDocuments).Concat(project.AnalyzerConfigDocuments))
            .Select(document => document.FilePath)
            .OfType<string>()
            .Where(filePath => !_files.ContainsKey(filePath));
        return written.Concat(seeded).ToList();
    }

    public string? WriteLockRoot(string? solutionRoot) => null;

    public bool OnSolutionInjected(Solution solution)
    {
        _files.Clear();
        _directories.Clear();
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
        var readsDisk = ReadThroughToDisk || Path.GetFileName(path).Equals(".editorconfig", StringComparison.OrdinalIgnoreCase);
        return readsDisk && File.Exists(path)
            ? new Entry(File.ReadAllText(path), DiskFileSystem.Instance.HasUtf8Bom(path), File.GetLastWriteTimeUtc(path))
            : null;
    }
}
