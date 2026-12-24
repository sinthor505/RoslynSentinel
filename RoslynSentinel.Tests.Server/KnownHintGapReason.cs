namespace RoslynSentinel.Tests.Server;

// Why a hint-surface gap is recorded in docs/known-hint-surface-gaps.txt.
internal enum KnownHintGapReason
{
    /// <summary>By design: the asyncify scan tools that AsyncMigrationHint and DetectorListHint name are not on the toolset.</summary>
    AsyncifyToolsNotOnToolset,

    /// <summary>By design: the drift, halt, ledger, load and workspace-reload tools the admin hints name are not on the toolset.</summary>
    AdminToolsNotOnToolset,

    /// <summary>By design: the extraction tools ExtractMembersAlternativeHint names are not on the toolset.</summary>
    ExtractMembersToolsNotOnToolset,

    /// <summary>By design: GetFileOutline and Build, named by SourceOutlineHint and CompileCheckHint, are not on the toolset.</summary>
    OutlineAndBuildToolsNotOnToolset,

    /// <summary>The fact type comes from a Services.* assembly, counted as shared since 2026-12-24; the tool its hint names is not on the toolset. Recorded when the check was widened, not reviewed per tool.</summary>
    ServicesFactToolNotOnToolset,

    /// <summary>A real gap; fix deferred by the owner on 2026-12-20, fixed when it bites.</summary>
    DeferredGapFixWhenItBites,
}
