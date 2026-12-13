using System.Text;
using RoslynSentinel.Common.ContentHash;

namespace RoslynSentinel.Common.WorkspaceManagement;

internal static class WorkspaceFileContent
{
    // SHA-256 of the given content, hex-encoded lowercase. Cheap relative to the I/O already
    // being done on both the write side (content is already in memory) and the watcher side
    // (which already reads the file to do an equivalent content comparison -> see
    // OnFileSystemChanged). Not a security boundary -> just a fast, collision-safe-enough content
    // fingerprint -> so SHA-256 is used for its BCL support and zero extra dependency, not because
    // cryptographic strength matters here.
    internal static string ComputeContentHash(string content) => ContentFingerprint.Compute(content);

    // The text a File.ReadAllText of the written file returns: a verbatim write of text that starts with U+FEFF emits the UTF-8 BOM, which that read drops.
    internal static string DiskReadView(string writtenText, bool verbatim) => verbatim && writtenText.Length > 0 && writtenText[0] == '﻿' ? writtenText[1..] : writtenText;

    // Same decoding as File.ReadAllText (UTF-8 default, BOM detection) so hashes/comparisons are
    // byte-identical, but opened FileShare.ReadWrite | Delete: File.ReadAllText uses FileShare.Read, which
    // makes a concurrent File.Delete/rename of the same path by another fixture or process fail with an
    // IOException while this (watcher-thread) read has it open.
    internal static string ReadAllTextShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    // The single definition of "this document's in-memory text equals what is on disk", shared by
    // GetContentExternalFileChangesAsync (full scan) and IsTrackedDocumentUnchangedOnDisk (watcher).
    internal static bool DocumentTextMatchesDisk(string inMemoryText, string onDiskText)
        => string.Equals(inMemoryText, onDiskText, StringComparison.Ordinal);

    /// <summary>
    /// Returns true if the file at the given path starts with a UTF-8 BOM (0xEF 0xBB 0xBF).
    /// </summary>
    internal static bool HasUtf8BomAsync(string filePath)
    {
        try
        {
            using var file = System.IO.File.OpenRead(filePath);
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
}
