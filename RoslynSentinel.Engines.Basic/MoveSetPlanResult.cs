using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Engines.Basic;

/// <summary>The planned result of a multi-file move: the moves, the document changes, the paths to delete and the facts found.</summary>
public sealed record MoveSetPlanResult(
    IReadOnlyList<PlannedFileMove> Moves,
    DocumentChangeSet Changes,
    IReadOnlyList<FilePathWrapper> DeletePaths,
    IReadOnlyList<MoveFact> Facts,
    IReadOnlyList<NeededProjectEdge> Edges,
    // Added in Step 10: stage 2 needs the folder-pair source roots; PlannedFileMove does not carry them.
    IReadOnlyList<string>? SourceFolders = null);

/// <summary>One planned file move, with its source and destination projects when known.</summary>
public sealed record PlannedFileMove(
    FilePathWrapper Source,
    FilePathWrapper Destination,
    string? SourceProjectName,
    string? DestinationProjectName,
    bool FromFolderPair);

/// <summary>Why a move set member was refused.</summary>
public enum MoveOffenderReason
{
    Missing,
    Binary,
    NotUtf8,
    SamePath,
    DestinationExists,
    DuplicateDestination,
    OutsideLoadedProject,
    OverCap,
}

/// <summary>One refused move set member, with its reason and detail.</summary>
public sealed record MoveOffender(string Path, MoveOffenderReason Reason, string Detail)
{
    /// <summary>The tool error code for a refusal reason.</summary>
    public static string ErrorCodeOf(MoveOffenderReason reason)
    {
        switch (reason)
        {
            case MoveOffenderReason.Missing:
                return FailureCode.NotFound;
            case MoveOffenderReason.Binary:
            case MoveOffenderReason.NotUtf8:
                return FailureCode.TargetIneligible;
            case MoveOffenderReason.SamePath:
            case MoveOffenderReason.DestinationExists:
            case MoveOffenderReason.DuplicateDestination:
            case MoveOffenderReason.OutsideLoadedProject:
            case MoveOffenderReason.OverCap:
                return FailureCode.InvalidArgument;
            default:
                throw new ArgumentOutOfRangeException(nameof(reason), reason, null);
        }
    }
}

/// <summary>The kinds of facts a move set plan reports.</summary>
public enum MoveFactKind
{
    KeptNamespace,
    SourceCsprojItemNamesFolder,
    MissingProjectReference,
    MissingInternalsVisibleTo,
    MissingPackageReference,
    EdgeWouldCloseCycle,
    CsprojEdgeAdded,
    EmptySourceFolderLeft,
    ReloadPending,
    WorkspaceChangedDuringGate,
    BuildOutputSkipped,
}

/// <summary>A typed fact found while planning a move set, lifted to a finding for the caller.</summary>
public sealed record MoveFact(MoveFactKind Kind, string Subject, string? Detail = null);

/// <summary>The kinds of project edge a move set may need.</summary>
public enum ProjectEdgeKind
{
    ProjectReference,
    InternalsVisibleTo,
}

/// <summary>A project edge the move set needs but that is absent, with the reason it is needed.</summary>
public sealed record NeededProjectEdge(ProjectEdgeKind Kind, string FromProject, string ToProject, string Reason);

/// <summary>
/// One reference location between a requested (moved) file and a type declared in another file: to a type declared in a requested file from any file,
/// or from a requested file to a type declared in a non-requested file. Paths are absolute; projects are the current (pre-move) project names.
/// </summary>
public sealed record MoveSetReference(
    string FromFile,
    string FromProject,
    bool FromRequested,
    string ToFile,
    string ToProject,
    bool ToRequested,
    string TypeName,
    bool TypeIsInternal,
    int Line);

/// <summary>The result of one edge analysis pass: the edges to add, the ProjectReference edges withheld as cyclic, the missing-package facts, and the typed reference rows.</summary>
public sealed record MoveSetEdgeAnalysis(IReadOnlyList<NeededProjectEdge> Accepted, IReadOnlyList<NeededProjectEdge> Cyclic, IReadOnlyList<MoveFact> PackageFacts)
{
    /// <summary>The reference rows behind the edges (one per non-candidate reference location); empty when the analyzer did not run.</summary>
    public IReadOnlyList<MoveSetReference> References { get; init; } = [];
}

/// <summary>Diagnostics grouped by the move set file they bind to.</summary>
public sealed record MoveSetErrorGroup(string FilePath, string? SourcePath, bool OutsideSet, IReadOnlyList<string> Diagnostics);

/// <summary>A move set was refused; carries each refused member in <see cref="Offenders"/>.</summary>
public sealed class MoveSetRefusedException : EditRefusedException
{
    // placeholder: ErrorCode is computed from Offenders, set after the base constructor
    public MoveSetRefusedException(string message, IReadOnlyList<MoveOffender> offenders) : base(FailureCode.InvalidArgument, message)
    {
        Offenders = offenders;
    }

    /// <summary>The refused move set members, in request order.</summary>
    public IReadOnlyList<MoveOffender> Offenders { get; }

    public override string ErrorCode
        => Offenders.Count == 0
            ? FailureCode.InvalidArgument
            : Offenders.Select(o => MoveOffender.ErrorCodeOf(o.Reason)).Distinct().Count() == 1
                ? MoveOffender.ErrorCodeOf(Offenders[0].Reason)
                : FailureCode.TargetIneligible;

    /// <summary>The refused members as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => Offenders.Count == 0 ? null : Offenders.Cast<object>().ToList();
}

/// <summary>Why a file stays behind in a movable-subset move.</summary>
public enum MoveBlockerKind
{
    /// <summary>A file that stays still references a type declared in the file, from a project that cannot see the destination project.</summary>
    ReferencedFrom,

    /// <summary>A file that stays references an internal type declared in the file; the type would become cross-assembly.</summary>
    InternalAccess,

    /// <summary>The file needs a type of a staying file whose project depends on the destination project, so the needed reference would close a cycle.</summary>
    Needs,
}

/// <summary>One reason a file cannot move: the other file, the type and the line of the reference (paths as the producer sets them).</summary>
public sealed record MoveBlocker(MoveBlockerKind Kind, string MovedFile, string OtherFile, string TypeName, int Line);

/// <summary>A requested file that stays behind: its total blocker count and the first blockers (ordered by other file, then line).</summary>
public sealed record MoveLeftBehind(string File, int BlockerCount, IReadOnlyList<MoveBlocker> Blockers);

/// <summary>
/// Input of the movable-subset planner. Files are absolute paths; project names are as the analyzer reports them (pre-move).
/// <paramref name="SeesDestination"/> holds the destination project and every project that can see it; <paramref name="CyclicWithDestination"/> the projects that depend on it.
/// </summary>
public sealed record MoveSetSubsetInput(
    IReadOnlyList<string> RequestedFiles,
    string SourceProject,
    string DestinationProject,
    IReadOnlySet<string> SeesDestination,
    IReadOnlySet<string> CyclicWithDestination,
    IReadOnlyList<MoveSetReference> References);

/// <summary>The movable-subset decision: the files that move (request order) and the files that stay with their blockers (ordered by file).</summary>
public sealed record MoveSetSubsetPlan(IReadOnlyList<string> MovedFiles, IReadOnlyList<MoveLeftBehind> LeftBehind);

/// <summary>A move set was refused because of the references between its files and the projects (a project cycle, or nothing movable); carries the blockers.</summary>
public sealed class MoveSetCycleRefusedException : EditRefusedException
{
    public MoveSetCycleRefusedException(string message, IReadOnlyList<MoveBlocker> blockers) : base(FailureCode.InvalidArgument, message)
    {
        Blockers = blockers;
    }

    /// <summary>The blocking references, one row per reference.</summary>
    public IReadOnlyList<MoveBlocker> Blockers { get; }

    /// <summary>The blockers as objects; null when there are none.</summary>
    public override IReadOnlyList<object>? StructuredDetail => Blockers.Count == 0 ? null : Blockers.Cast<object>().ToList();
}
