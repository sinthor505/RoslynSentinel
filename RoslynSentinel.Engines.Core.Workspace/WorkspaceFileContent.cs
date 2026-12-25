
using RoslynSentinel.Common.ContentHash;

namespace RoslynSentinel.Engines.Core.Workspace;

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

    // The single definition of "this document's in-memory text equals what is on disk", shared by
    // GetContentExternalFileChangesAsync (full scan) and IsTrackedDocumentUnchangedOnDisk (watcher).
    internal static bool DocumentTextMatchesDisk(string inMemoryText, string onDiskText)
        => string.Equals(inMemoryText, onDiskText, StringComparison.Ordinal);
}
