namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// What a doc trailer scan, ID validation or close ended with. Carried as a <c>[JsonIgnore]</c> property on the result records
/// (never on the wire); a hand-built result keeps <see cref="Unspecified"/>.
/// </summary>
public enum DocumentationOutcome
{
    Unspecified = 0,
    DocsTreeUnreadable,
    GitHistoryUnreadable,
    Scanned,
    InvalidDocId,
    IdNotFound,
    IdFound,
    IdAmbiguous,
    LinkScanTimedOut,
    StatusTextInvalid,
    AmbiguousIdRefused,
    AlreadyClosed,
    NotGenreChild,
    DestinationExists,
    DocUnreadable,
    StatusLineMissing,
    DestinationAppeared,
    WriteInterrupted,
    Closed,
}
