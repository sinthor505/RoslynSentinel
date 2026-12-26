namespace RoslynSentinel.Tools.Core;

public static class ToolParams
{
    public const string UseScratchDir =
        "Obsolete: on Build the same as level=fullBuildThrowaway (it also turns fullBuild into it); ignored by RunTest.";

    public const string RepoPath =
        "Absolute path of a git worktree of this repo (Build: full levels): builds/tests there with its own bin/obj; worktreeCommit names its HEAD. scopeName still names loaded-solution items.";

    public const string BuildLevel =
        "quickBuild: in-memory diagnostics. fullBuildThrowaway (default): `dotnet build` into .roslynsentinel/build/<instance>/, projects' bin/ untouched. fullBuild: builds the projects' own bin/obj; only this level updates bin/ (isServerBinaryStale).";

    public const string BuildDescription =
        "Compiles the solution. level=quickBuild: in-memory Roslyn diagnostics (fast). Default level=fullBuildThrowaway: runs `dotnet build` (slower; also catches NuGet restore, resource and post-build failures) into a per-server output folder. Success returns the outcome, project count and error/warning counts. Failure returns error counts by project/file/code, all errors (root-cause project first) and DownstreamErrorCount; when the result is large the response pages errors (offset/limit) via GetLargeResult(reason: \"<why you call this>\", resultId: \"<resultId>\"). Output tails and warnings need includeOutput / includeWarnings. Full builds honour scope=project/file (that project only)."; // hint-ok: const [Description] text cannot call ToolCallHint; names required params

    public const string RunTestDescription =
        "Runs `dotnet test` on the solution or one project. Returns TotalCount/PassedCount/FailedCount/SkippedCount, a FailureSummary grouping failures by shared cause, and a Results list (resultsType, default failed; capped by maxDetails; OmittedResultCount counts rows beyond it). The run is saved to files (paths in runFiles) that hold the full data; long inline text is cut. Each failed row has className, projectName and detailFile (its message, stack and output). Row output is inline only with includeOutput=true, on failed rows. filter goes to `dotnet test --filter`; an unresolvable filter is a distinct error from zero matches. Failed tests are rerun alone (skipped above 20 failures); those that pass count as passed and are listed in passedOnRerun. The runFiles directory holds the TRX files.";

    public const string RunTestSuite =
        "fast (default) skips [Category(\"OutOfProcess\")] (git/build/process) fixtures unless filter is exactly FullyQualifiedName=<one test>; full adds them (solution-wide about 30 min; run nightly).";

    public const string ProjectName =
        "Project name returned by Search(reason: \"<why you call this>\", mode: \"symbol\") in the projectName field. " +
        "Must match exactly - case-sensitive."; // hint-ok: const [Description] text cannot call ToolCallHint; names required params

    public const string DocCommentId =
        "Uniquely identifies the symbol across the codebase. " +
        "Use the Search(reason: \"<why you call this>\", mode: \"symbol\") tool to obtain this value. " +
        "Do not construct this value - pass it exactly as returned by Search(reason: \"<why you call this>\", mode: \"symbol\")."; // hint-ok: const [Description] text cannot call ToolCallHint; names required params

    // Validate-and-apply workflow
    public const string AutoStage =
        "false = return content without writing.";

    public const string ValidateOnApply =
        "true = reject a change that adds compiler errors. false = apply and report them.";

    public const string DryRun =
        "true = validate only, don't write.";

    public const string ReturnDiff =
        "true = include a diff in the response.";

    // The one batch-semantics sentence shared by every batch-edit param (SnippetEdits, ModifierEdits, ...).
    public const string BatchSemantics =
        "Edits resolve against the original file content and apply atomically; two overlapping edits are rejected.";

    // Context disambiguation
    /*
    public const string ContextSnippet =
        "Short unique fragment identifying the target when its name alone is ambiguous, copied verbatim from a prior result.";
    */
    public const string ContextSnippet = "Short verbatim line from the source, unique in the file; add lineBefore/lineAfter if still ambiguous.";

    // The Member containerName text, shared by every tool that selects a declaration by its containing type.
    public const string ContainerName =
        "The type that holds the member (for a local function, its type or enclosing method).";

    public const string LineBefore =
        "Line before contextSnippet.";

    public const string LineAfter =
        "Line after contextSnippet.";

    // ReplaceSnippet match selectors: values are printed by the ambiguity error.
    public const string ReplaceSnippetWithinMember =
        "Name of the member containing the intended oldContent match, as printed by the ambiguity error.";

    public const string ReplaceSnippetMatchLine =
        "Only needed when oldContent matches more than once: the 1-based start line of the intended match, copied from the ambiguity error. Omit it otherwise.";

    /*
    public const string OldContent =
        "REQUIRED. Verbatim text to find and replace - copied exactly from a prior tool result " +
        "(ReadFile/GetMethodSource/etc.), not retyped from memory. Matched as a literal substring " +
        "first, falling back to whitespace-normalized matching. Must be short (a startup-configured " +
        "line/char limit, reported in the error if exceeded) - this tool is for small, localized " +
        "edits only. If it matches more than once, widen it with a neighbouring line or pass matchLine from the error's candidate list.";

    */
    public const string OldContent = "Text to find and replace; indentation and the amount of spacing may differ from the file. Default limit of 2000 characters.";

    /*
    public const string NewContent =
        "REQUIRED. Verbatim replacement text for oldContent. May be empty (pure deletion) or longer " +
        "than oldContent (net insertion), as long as it stays within the size limit (a startup-" +
        "configured line/char limit, reported in the error if exceeded).";
    */
    public const string NewContent = "Replacement text, re-indented to the file. Default limit of 2000 characters.";

    public const string ContainingTypeName =
        "Name of the type that directly declares the target. Only needed when the target's name AND " +
        "contextSnippet are still ambiguous (e.g. identical members on two sibling types).";

    // Enum value sets
    public const string AccessibilityValues =
        "\"public\"|\"private\"|\"internal\"|\"protected\"|\"protected internal\"|\"private protected\"";

    public const string ListAllKindValues =
        "\"all\"|\"namespace\"|\"class\"|\"interface\"|\"method\"|\"property\"|\"struct\"|\"record\"|\"enum\"|\"enum member\"|\"constructor\"|\"field\"|\"event\"|\"indexer\"|\"operator\"|\"conversion\"|\"destructor\"|\"delegate\"";

    public const string SearchModeValues =
    "\"text\"|\"symbol\"|\"references\"|\"callers\"|\"implementations\"|\"attribute\"|\"all\"|\"namespace\"|\"class\"|\"interface\"|\"method\"|\"property\"|\"struct\"|\"record\"|\"enum\"|\"enum member\"|\"constructor\"|\"field\"";

    public const string SymbolKindFilter =
        "\"type\"|\"method\"|\"property\"|\"field\"|\"event\"|\"any\" (default)";

    public const string AddOrRemoveAction =
        "\"add\"|\"remove\"";

    public const string DiagnosticScope =
        "\"file\" (scopeName = filePath) | \"project\" (scopeName = projectName) | \"solution\" (scopeName ignored)";

    public const string MethodNameWithSignature =
        "The method or constructor name. For overloads add the parameter types: Run(int, string).";

    // Transcript review
    public const string Reason =
        "Why you call this (min 10 chars, has a space).";
    /*
    // Testing with empty reason to reduce tool schema token usage. Observing model compliance.
    //public const string Reason = ""; // empty reason description caused models to omit the field or be surprised by the constraints, reverted to original.
    */

    public const string SnippetEdits =
 "Batch form of filePath/oldContent/newContent; oldContent+newContent beside it adds an item. " + BatchSemantics +
 " Each edit has the same size limits.";

    public const string ModifierEdits =
 "Batch form of filePath/targetName/modifier/action - use it instead of them, not with them. " + BatchSemantics +
 " A file holding an 'add static' conversion must not be targeted by other edits in the same batch; " +
 "two members that only use each other can be listed together.";

    public const string MoveFileMoves =
 "Pairs of sourcePath and destinationPath; a single move is a list of one.";

    public const string AddProjectReferences =
        "true = when the moved files need project references to compile, add them to the project file in the same undoable change. false (default): the needed references are only reported.";

    public const string AddInternalsVisibleTo =
        "true = when the moved files need InternalsVisibleTo across the new project boundary, add it to the project file in the same undoable change. false (default): the needed grants are only reported.";

    public const string MovableSubsetOnly =
        "true = move only the files nothing outside the moved set still needs; the rest stay, listed in leftBehind. Default false.";

    // Added by ModifyAttribute batch support
    public const string AttributeEdits =
    "Batch form of the singular filePath/targetName/existingAttribute/action/newAttribute params - use it instead of them, not with them. " + BatchSemantics;

    // Added by ModifyBaseType batch support
    public const string BaseTypeEdits =
    "Batch form of filePath/typeName/baseTypeName/action - use it instead of them, not with them. " + BatchSemantics;

    // ---- Merged-tool shared text ----
    // In claude-lean, ParameterEdit replaces MethodSignature + ConstructorParameter, and Declaration replaces
    // ModifyModifier + ChangeAccessibility + ModifyAttribute + ModifyBaseType. A clause that both a merged tool and a
    // source tool emit lives here ONCE and is referenced from both, so editing it changes both. The wrapper text around
    // each clause (operation prefixes, per-tool examples) intentionally differs and stays on the tools.
    // MergedToolDescriptionSyncTests pins that both sides still emit these clauses.

    // ParameterEdit <-> MethodSignature / ConstructorParameter: defaultValue = Lead + examples + Tail.
    public const string DefaultValueLead =
        "add only. Default value for the new parameter (e.g. ";

    public const string DefaultValueTail =
        "); omit for a required parameter. To default to null use nullDefault:true, not the string \"null\". Mutually exclusive with nullDefault.";

    // nullDefault: ParameterEdit = Lead + "." + Tail; MethodSignature/ConstructorParameter = Lead + " (use instead of ...)." + Tail.
    public const string NullDefaultLead =
        "add only. Sets the new parameter's default to the null literal";

    public const string NullDefaultTail =
        " Mutually exclusive with defaultValue.";

    // fieldName: ConstructorParameter = "add only. " + clause; ParameterEdit = "constructor, add only. " + clause.
    public const string FieldNameOverride =
        "Overrides the derived field name (_camelCase); paramName and its underscore-prefixed form both resolve to '_paramName'.";

    // operation: the remove clause, followed by " the operation refuse." (MethodSignature) or " it refuse." (ParameterEdit).
    public const string RemoveNamedParameter =
        "removes the parameter paramName at any position, with its argument at every call site (overrides and interface members change together); a call that cannot be rewritten (method group) or a body still using it makes";

    // operation/action: the two params-modifier values of MethodSignature and ParameterEdit.
    public const string ParamsModifierActions =
        "addParams/removeParams: params modifier on the last parameter.";

    // callSiteFixups: Targets, then Keys, then the per-tool middle, then Fallback + " key." (ParameterEdit) or " exact key." (ConstructorParameter).
    public const string CallSiteTargets =
        "(new, target-typed new, `: this(...)`, `: base(...)`)";

    public const string CallSiteKeys =
        "so the parameter can be required instead of defaulted. Key: \"FilePath:Line\" (full path, 1-based line), \"FilePath:*\" (every call site in that file) or \"*\" (every call site);";

    public const string CallSiteFallback =
        "A site with no matching key falls back to defaultValue/nullDefault, else the call is rejected listing each unresolved site's";

    // Declaration <-> ModifyModifier / ModifyAttribute / ModifyBaseType.
    public const string AddStaticUnsupported =
        "auto-properties, init accessors, virtual/override/abstract members, interface implementations, members of generic types";

    // existingAttribute: ModifyAttribute = "The " + clause; Declaration = "attribute: the " + clause.
    public const string AttributeNameClause =
        "attribute to add/replace/remove, with or without [ ] brackets. remove deletes every same-named attribute on the target; argument text (for example Obsolete(\"old\")) narrows it to one.";

    // newAttribute: ModifyAttribute = "action=replace: " + clause; Declaration = "attribute, action=replace: " + clause.
    public const string NewAttributeClause =
        "the attribute to replace existingAttribute with.";

    // baseTypeName: ModifyBaseType = "The " + clause; Declaration = "baseType: the " + clause.
    public const string BaseTypeNameClause =
        "base type or interface name.";
}
