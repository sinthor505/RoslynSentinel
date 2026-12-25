using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

/// <summary>
/// What MoveFile does about the namespace of a moved .cs file. keep (any set): the text moves unchanged and the namespace stays as written.
/// copyAndObsolete: only for a set that expands to exactly one .cs file; it copies the file with the folder-derived namespace, marks the old types
/// [Obsolete] and migrates callers. update: every moved .cs file gets the namespace its destination folder gives (files may differ), and callers outside the set are rewritten. Non-.cs files accept only keep.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MoveFileNamespaceHandling
{
    keep,
    update,
    copyAndObsolete
}
