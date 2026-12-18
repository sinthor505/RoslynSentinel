namespace RoslynSentinel.Services.Basic.FileEdits;

public enum ExternalFileDriftOperation
{
    Status,
    List,
    Acknowledge,
    LedgerList,
    LedgerFix,
    LedgerRelease
}

public enum ExternalFileDriftAcknowledgeScope
{
    ConfirmWithListedFiles,
    ConfirmAll
}
