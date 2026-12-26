using System.Text;

using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.WorkspaceManagement;

/// <summary>The disk access of a workspace: what apply, fold, status and drift need. <see cref="DiskFileSystem"/> is the default.</summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    /// <summary>Creates the directory and its missing parents; an existing one is not an error.</summary>
    void CreateDirectory(string path);

    /// <summary>The files and directories directly in <paramref name="path"/>, as full paths.</summary>
    IEnumerable<string> EnumerateFileSystemEntries(string path);

    /// <summary>Deletes an empty directory; throws <see cref="IOException"/> when it is missing or not empty.</summary>
    void DeleteEmptyDirectory(string path);

    /// <summary>Reads without the per-path lock.</summary>
    Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken);

    /// <summary>Reads under the per-path lock.</summary>
    Task<string> ReadAllTextAsync(FilePathWrapper path, CancellationToken cancellationToken);

    /// <summary>Reads under the per-path lock; null when the file does not exist.</summary>
    Task<string?> ReadAllTextIfExistsAsync(FilePathWrapper path, CancellationToken cancellationToken);

    /// <summary>Reads without the per-path lock.</summary>
    Task<string> ReadAllTextUnlockedAsync(string path, CancellationToken cancellationToken);

    /// <summary>Synchronous read that does not block a concurrent delete or rename.</summary>
    string ReadAllTextShared(string path);

    /// <summary>True when the file starts with a UTF-8 BOM; false when it does not or cannot be read.</summary>
    bool HasUtf8Bom(string path);

    DateTime GetLastWriteTimeUtc(string path);

    /// <summary>Writes under the per-path lock; a null encoding means UTF-8 without BOM.</summary>
    Task WriteAllTextAsync(FilePathWrapper path, string content, Encoding? encoding, CancellationToken cancellationToken);

    /// <summary>Deletes under the per-path lock; a missing file is not an error.</summary>
    Task DeleteAsync(FilePathWrapper path, CancellationToken cancellationToken);

    /// <summary>The directory to take the cross-process write lock in, or null to take none.</summary>
    string? WriteLockRoot(string? solutionRoot);

    /// <summary>Called when a solution is handed to the workspace without a load; true when it counts as loaded.</summary>
    bool OnSolutionInjected(Solution solution);
}

/// <summary>A workspace that hands services the file system it reads and writes, so they see the same files.</summary>
[WorkspaceView]
public interface IFileSystemSource
{
    IFileSystem FileSystem { get; }
}

public static class FileSystemSourceExtensions
{
    /// <summary>The workspace's own file system; the real disk for a workspace that is not a <see cref="IFileSystemSource"/>.</summary>
    public static IFileSystem FileSystemOrDisk(this IWorkspaceManager workspaceManager) =>
        (workspaceManager as IFileSystemSource)?.FileSystem ?? DiskFileSystem.Instance;
}

/// <summary>The real file system.</summary>
public sealed class DiskFileSystem : IFileSystem
{
    public static DiskFileSystem Instance { get; } = new();

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public IEnumerable<string> EnumerateFileSystemEntries(string path) => Directory.EnumerateFileSystemEntries(path);

    public void DeleteEmptyDirectory(string path) => Directory.Delete(path, recursive: false);

    public Task<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken) => File.ReadAllBytesAsync(path, cancellationToken);

    public Task<string> ReadAllTextAsync(FilePathWrapper path, CancellationToken cancellationToken) => FileIoHelper.ReadAllTextAsync(path, cancellationToken);

    public Task<string?> ReadAllTextIfExistsAsync(FilePathWrapper path, CancellationToken cancellationToken) => FileIoHelper.ReadAllTextIfExistsAsync(path, cancellationToken);

    public Task<string> ReadAllTextUnlockedAsync(string path, CancellationToken cancellationToken) => File.ReadAllTextAsync(path, cancellationToken);

    // Same decoding as File.ReadAllText (UTF-8 default, BOM detection) so hashes/comparisons are
    // byte-identical, but opened FileShare.ReadWrite | Delete: File.ReadAllText uses FileShare.Read, which
    // makes a concurrent File.Delete/rename of the same path by another fixture or process fail with an
    // IOException while this (watcher-thread) read has it open.
    public string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public bool HasUtf8Bom(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> buffer = stackalloc byte[3];
            int bytesRead = file.Read(buffer);
            return bytesRead == 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF;
        }
        catch
        {
            // If we can't read the file, assume no BOM.
            return false;
        }
    }

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public Task WriteAllTextAsync(FilePathWrapper path, string content, Encoding? encoding, CancellationToken cancellationToken) => FileIoHelper.WriteAllTextAsync(path, content, encoding, cancellationToken);

    public Task DeleteAsync(FilePathWrapper path, CancellationToken cancellationToken) => FileIoHelper.DeleteAsync(path, cancellationToken);

    public string? WriteLockRoot(string? solutionRoot) => solutionRoot;

    public bool OnSolutionInjected(Solution solution) => false;
}
