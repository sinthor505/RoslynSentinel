using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;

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
