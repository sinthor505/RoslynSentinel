using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Basic.MemberEdit;

public class MemberEditEngine
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly StructuralRefinementEngine _structuralRefinementEngine;

    public MemberEditEngine(IWorkspaceManager workspaceManager, StructuralRefinementEngine structuralRefinementEngine)
    {
        _workspaceManager = workspaceManager;
        _structuralRefinementEngine = structuralRefinementEngine;
    }

    public async Task<DocumentEditResult> InsertMemberAfterAsync(FilePathWrapper filePath, string containerName, string afterMemberName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Could not read '{filePath}' as a C# syntax tree, so Member cannot insert a member after the anchor. It may not be a C# document in the loaded solution: check the path with {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()))}, or reload with {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))}.");
        }

        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, containerName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw new NotFoundException(await SyntaxTargetMessages.BuildContainerNotFoundMessageAsync(solution, root, containerName, cancellationToken), MissingTargetKinds.Type, containerName);
        }

        if (container is not TypeDeclarationSyntax typeDecl)
        {
            // Fallback: append (also covers enum containers, which AddMembersAsync rejects loudly
            // rather than silently no-op'ing - see docs/current/issue_member_add_silent_persistence.md).
            return await AddMembersAsync(filePath, containerName, newMemberSource, null, null, null, cancellationToken);
        }

        var newMembers = MemberSnippetParser.ParseNewMemberDeclarations(newMemberSource, "Cannot edit: invalid member source.");
        var insertedDescription = MemberSnippetParser.DescribeAddedMembers(newMembers);
        var insertIndex = ResolveInsertAnchorIndex(filePath, typeDecl, containerName, "insertAfterMemberName", afterMemberName, newMemberNames: newMembers.Select(SyntaxTargetResolver.GetMemberName).OfType<string>().ToList()) + 1;
        var updatedText = await RoslynFormattingHelper.InsertMemberDeclarationsAndFormatInsertionAsync(document, root!, typeDecl, insertIndex, newMembers, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        await AddMemberCallBindingCheck.RequireKeepsBindingsAsync(solution, document, typeDecl, newMembers, insertIndex, updatedText, cancellationToken);

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Added {insertedDescription}.",
            UpdatedText = updatedText
        };
    }

    public async Task<DocumentEditResult> InsertMemberBeforeAsync(FilePathWrapper filePath, string containerName, string beforeMemberName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Could not read '{filePath}' as a C# syntax tree, so Member cannot insert a member before the anchor. It may not be a C# document in the loaded solution: check the path with {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()))}, or reload with {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))}.");
        }

        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, containerName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw new NotFoundException(await SyntaxTargetMessages.BuildContainerNotFoundMessageAsync(solution, root, containerName, cancellationToken), MissingTargetKinds.Type, containerName);
        }

        if (container is not TypeDeclarationSyntax typeDecl)
        {
            // Fallback: append (also covers enum containers, which AddMembersAsync rejects loudly
            // rather than silently no-op'ing - see docs/current/issue_member_add_silent_persistence.md).
            return await AddMembersAsync(filePath, containerName, newMemberSource, null, null, null, cancellationToken);
        }

        var newMembers = MemberSnippetParser.ParseNewMemberDeclarations(newMemberSource, "Cannot edit: invalid member source.");
        var insertedDescription = MemberSnippetParser.DescribeAddedMembers(newMembers);
        var insertIndex = ResolveInsertAnchorIndex(filePath, typeDecl, containerName, "insertBeforeMemberName", beforeMemberName, newMemberNames: newMembers.Select(SyntaxTargetResolver.GetMemberName).OfType<string>().ToList());
        var updatedText = await RoslynFormattingHelper.InsertMemberDeclarationsAndFormatInsertionAsync(document, root!, typeDecl, insertIndex, newMembers, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        await AddMemberCallBindingCheck.RequireKeepsBindingsAsync(solution, document, typeDecl, newMembers, insertIndex, updatedText, cancellationToken);

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Added {insertedDescription}.",
            UpdatedText = updatedText
        };
    }

    /// <summary>
    /// Index in <paramref name="typeDecl"/>'s direct members of the insert anchor named <paramref name="anchorName"/>.
    /// Throws <see cref="NotFoundException"/> when no direct member has that name and <see cref="AmbiguousTargetException"/>
    /// (with candidates) when several do: addMember's contextSnippet/lineBefore/lineAfter locate the container, so an overloaded
    /// anchor cannot be narrowed. Nothing is written in either case.
    /// </summary>
    private static int ResolveInsertAnchorIndex(FilePathWrapper filePath, TypeDeclarationSyntax typeDecl, string containerName, string anchorParam, string anchorName, IReadOnlyCollection<string>? newMemberNames = null)
    {
        var members = typeDecl.Members;
        var matches = Enumerable.Range(0, members.Count)
            .Where(i => SyntaxTargetResolver.GetMemberName(members[i]) == anchorName)
            .ToList();
        if (matches is [var anchorIndex])
        {
            return anchorIndex;
        }

        if (matches.Count == 0)
        {
            var names = members.Select(SyntaxTargetResolver.GetMemberName).OfType<string>().Distinct().ToList();
            var unnamed = members.Count(m => SyntaxTargetResolver.GetMemberName(m) is null);
            throw new NotFoundException(MemberRefactoringNotFound.BuildInsertAnchorNotFoundMessage(anchorParam, anchorName, "container", containerName, names, unnamed, newMemberNames), MissingTargetKinds.Member, anchorName);
        }

        var candidates = new List<AmbiguousCandidate>();
        foreach (var index in matches.Take(10))
        {
            var member = members[index];
            var lines = member.ToString().Split('\n').Select(l => l.Trim()).ToList();
            var headerIndex = Math.Max(0, lines.FindIndex(l => l.Length > 0 && !l.StartsWith('[')));
            var header = lines[headerIndex];
            var shown = header.Length > 100 ? string.Concat(header.AsSpan(0, 100), "...") : header;
            var line = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1 + headerIndex;
            candidates.Add(new AmbiguousCandidate(filePath.ToString(), line, member.Kind().ToString().Replace("Declaration", string.Empty).ToLowerInvariant(), shown, containerName, shown, null, true));
        }

        var described = string.Join("; ", candidates.Select(c => $"line {c.Line} `{c.Signature}`"));
        // TODO: names Member outside the shared builders; move the next step to a Rendering hint (plan_shared_text_builders_typed_facts)
        throw new AmbiguousTargetException(
            $"Cannot edit: member '{anchorName}' ({anchorParam}) matches {matches.Count} members of container '{containerName}': {described}. "
            + "An insert anchor must be a unique member name, and addMember cannot narrow an overloaded anchor (contextSnippet/lineBefore/lineAfter locate the container, not the anchor). "
            + $"Next: pick a uniquely named neighbouring member as the anchor ({ToolCallHint.Call("Member", ("operation", "view"), ("containerName", containerName))} lists the members), or omit both anchors to append.",
            candidates);
    }

    /// <summary>Guard for the typed callers AddFieldAsync/AddPropertyAsync, which keep accepting exactly one declaration.</summary>
    private static void RequireSingleDeclaration(string source)
    {
        if (MemberSnippetParser.DetectMultipleMemberDeclarations(source, "addMember") is { } issue)
        {
            throw new InvalidArgumentException($"newMemberSource is invalid: {issue}");
        }
    }

    public async Task<DocumentEditResult> AddFieldAsync(FilePathWrapper filePath, string containerName, string fieldName, string fieldType, string accessibility = "private", bool isReadonly = false, bool isStatic = false, string? initializer = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, bool isConst = false, CancellationToken cancellationToken = default)
    {
        if (isConst)
        {
            // const fields are implicitly static and need a compile-time initializer, so isStatic/isReadonly are ignored here and refused by the tool layer.
            if (string.IsNullOrWhiteSpace(initializer))
            {
                throw new InvalidArgumentException("A const field needs an initializer.");
            }

            var constSource = $"{accessibility} const {fieldType} {fieldName} = {initializer};";
            RequireSingleDeclaration(constSource);
            return await AddMembersAsync(filePath, containerName, constSource, contextSnippet, lineBefore, lineAfter, cancellationToken);
        }

        var parts = new System.Text.StringBuilder();
        parts.Append(accessibility);
        if (isStatic)
        {
            parts.Append(" static");
        }

        if (isReadonly)
        {
            parts.Append(" readonly");
        }

        parts.Append($" {fieldType} {fieldName}");
        if (initializer != null)
        {
            parts.Append($" = {initializer}");
        }

        parts.Append(';');
        var source = parts.ToString();
        RequireSingleDeclaration(source);
        return await AddMembersAsync(filePath, containerName, source, contextSnippet, lineBefore, lineAfter, cancellationToken);
    }

    public async Task<DocumentEditResult> SortMembersAsync(FilePathWrapper filePath, string containerName, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var container = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(root?.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(c => c.Identifier.Text == containerName).ToList() ?? new List<TypeDeclarationSyntax>(), "Type", containerName);
        if (container == null)
        {
            // Deviation from the factory doc: the only tool that reaches this (ApplyClassCodeTransform sort_members) names the parameter className, so the retry hint says className, not this method's containerName.
            throw MemberRefactoringNotFound.Type(containerName, root, filePath.ToString(), "className");
        }

        static int CategoryOf(MemberDeclarationSyntax m) => m switch
        {
            FieldDeclarationSyntax => 0,
            ConstructorDeclarationSyntax => 1,
            DestructorDeclarationSyntax => 2,
            PropertyDeclarationSyntax => 3,
            IndexerDeclarationSyntax => 4,
            EventDeclarationSyntax or EventFieldDeclarationSyntax => 5,
            MethodDeclarationSyntax => 6,
            OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => 7,
            ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax or InterfaceDeclarationSyntax or EnumDeclarationSyntax => 8,
            _ => 9
        };
        static bool IsStatic(MemberDeclarationSyntax m) => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword));
        var sorted = container.Members.OrderBy(CategoryOf).ThenBy(m => IsStatic(m) ? 0 : 1).ThenBy(m => SyntaxTargetResolver.GetMemberName(m) ?? "").ToList();
        if (sorted.SequenceEqual(container.Members))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = (await document.GetTextAsync(cancellationToken)).ToString(),
                Message = "Members are already sorted - nothing to change."
            };
        }

        var newContainer = container.WithMembers(SyntaxFactory.List(sorted));
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root!, container, newContainer, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
        };
    }

    public async Task<DocumentEditResult> AddPropertyAsync(FilePathWrapper filePath, string containerName, string propertyName, string propertyType, string accessibility = "public", bool hasSetter = true, bool isInit = false, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var setter = hasSetter ? (isInit ? " init;" : " set;") : "";
        var source = $"{accessibility} {propertyType} {propertyName} {{ get;{setter} }}";
        RequireSingleDeclaration(source);
        return await AddMembersAsync(filePath, containerName, source, contextSnippet, lineBefore, lineAfter, cancellationToken);
    }

    /// <summary>
    /// Member(replace) for a local-function target: newMemberSource must be exactly one local function statement (nothing after it, no
    /// access modifiers, no diagnostics). Replaces through the same formatting path and AlreadyInTargetState check as members.
    /// </summary>
    private async Task<DocumentEditResult> ReplaceLocalFunctionAsync(FilePathWrapper filePath, Document document, SyntaxNode root, LocalFunctionStatementSyntax target, string newSource, string memberName, string? shadowedLocalFunctionHint, CancellationToken cancellationToken)
    {
        var owner = DescribeLocalFunctionOwner(target);
        var trimmed = newSource.Trim();
        var parsed = SyntaxFactory.ParseStatement(trimmed);
        var hasAccessModifier = parsed is LocalFunctionStatementSyntax parsedLocal && parsedLocal.Modifiers.Any(m =>
            m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword) || m.IsKind(SyntaxKind.InternalKeyword));
        if (parsed is not LocalFunctionStatementSyntax newLocal || parsed.FullSpan.Length != trimmed.Length || parsed.GetDiagnostics().Any() || hasAccessModifier)
        {
            throw new InvalidArgumentException($"'{memberName}' is a local function inside {owner}; newMemberSource must be exactly one local function statement (no access modifiers, no extra declarations).");
        }

        var description = $"local function '{newLocal.Identifier.ValueText}' inside {owner}";
        var replacedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target, newLocal,
            await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken,
            RoslynFormattingHelper.TriviaEditIntent.PreserveOld);
        if (string.Equals(replacedText, root.ToFullString(), StringComparison.Ordinal))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"// No change: the member already matches the requested declaration ({description}).",
                UpdatedText = root.ToFullString()
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Replaced with {description}.",
            UpdatedText = replacedText,
            Warnings = ReplaceWarnings(shadowedLocalFunctionHint)
        };
    }

    /// <summary>"Type.Member" naming the type and member that hold a local function; a part is omitted when absent.</summary>
    private static string DescribeLocalFunctionOwner(LocalFunctionStatementSyntax localFunction)
    {
        var ownerMember = localFunction.Ancestors().OfType<MemberDeclarationSyntax>().FirstInOrderOrDefault();
        var ownerType = localFunction.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrderOrDefault();
        var memberName = ownerMember == null ? null : SyntaxTargetResolver.GetMemberName(ownerMember);
        return string.Join(".", new[] { ownerType?.Identifier.ValueText, memberName }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>Warnings for a Member(replace) response: the shadowed local function hint, when present.</summary>
    private static string[]? ReplaceWarnings(string? shadowedLocalFunctionHint)
    {
        return shadowedLocalFunctionHint == null ? null : [shadowedLocalFunctionHint];
    }

    public async Task<DocumentEditResult> ReplaceMemberAsync(FilePathWrapper filePath, string memberName, string newSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        // A newMemberSource that declares a class or record targets the type of that name, even beside a same-named constructor.
        var replacesType = SyntaxFactory.ParseMemberDeclaration(newSource) is ClassDeclarationSyntax or RecordDeclarationSyntax;
        var (_, document, root, member, shadowedLocalFunctionHint) = await ResolveReplaceTargetAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, replacesType, cancellationToken);

        // A local function has its own grammar (one local function statement), so it is checked before the member-shaped rules below.
        if (member is LocalFunctionStatementSyntax localFunction)
        {
            return await ReplaceLocalFunctionAsync(filePath, document, root, localFunction, newSource, memberName, shadowedLocalFunctionHint, cancellationToken);
        }

        // Must run before the ContainsDiagnostics check below: a multi-member source always has
        // parse diagnostics (the 2nd declaration is skipped-token trivia on the 1st), so checking
        // diagnostics first misreported it as "not a valid member declaration".
        var multipleMembersIssue = MemberSnippetParser.DetectMultipleMemberDeclarations(newSource, "replace", memberName);
        if (multipleMembersIssue != null)
        {
            throw new InvalidArgumentException(multipleMembersIssue);
        }

        // A stray '}' would otherwise land in the generic message below; the specific check says what to remove.
        var braceIssue = MemberSnippetParser.DetectUnbalancedClosingBrace(newSource);
        if (braceIssue != null)
        {
            throw new InvalidArgumentException(braceIssue);
        }

        var newMember = SyntaxFactory.ParseMemberDeclaration(newSource);
        if (newMember == null || newMember.ContainsDiagnostics)
        {
            throw new InvalidArgumentException("newMemberSource is not a valid member declaration. Provide the full member (signature + body, e.g. 'private decimal Foo() { ... }'), " +
                "not just a statement or method body fragment.");
        }

        var trailingIssue = MemberSnippetParser.DetectTrailingUnparsedDeclaration(newSource, newMember);
        if (trailingIssue != null)
        {
            throw new InvalidArgumentException($"newMemberSource is invalid: {trailingIssue}");
        }

        IReadOnlyList<string> droppedMembers = [];
        if (newMember is BaseTypeDeclarationSyntax newType)
        {
            // A type declaration written over a member (no type of that name exists) would not compile; refuse it.
            if (member is not BaseTypeDeclarationSyntax oldType)
            {
                throw new InvalidArgumentException($"newMemberSource declares a type, but '{memberName}' is a member, not a type, so nothing was written. To replace a type use {ToolCallHint.Call("ReplaceSnippet")} or {ToolCallHint.Call("ApplyDiff")}.");
            }

            if (newType.Identifier.ValueText != oldType.Identifier.ValueText)
            {
                throw new InvalidArgumentException($"newMemberSource declares '{newType.Identifier.ValueText}' but memberName targets '{oldType.Identifier.ValueText}', and Member(replace) does not rename a type, so nothing was written."); // hint-ok: Member(replace) names the operation in prose
            }

            if (oldType is not TypeDeclarationSyntax oldDeclaration || newType is not TypeDeclarationSyntax newDeclaration || oldType.Kind() != newType.Kind())
            {
                var sourceText = await document.GetTextAsync(cancellationToken);
                var target = SyntaxTargetResolver.DescribeNode(oldType, oldType.Identifier.ValueText, sourceText);
                throw new TargetIneligibleException(TypeReplaceRefusalMessage(filePath.ToString(), memberName, [target], sourceText));
            }

            droppedMembers = TypeReplaceMemberDiff.Dropped(oldDeclaration, newDeclaration);
        }

        MultiVariableFieldGuard.RequireSiblingsKept(member, memberName, [newMember], filePath.ToString());

        // A doc comment in newMemberSource replaces the old one; with none, PreserveOld keeps the old leading trivia.
        var mergedLeading = MergeLeadingTriviaForReplace(member, newMember);
        var replacedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, member,
            mergedLeading.HasValue ? newMember.WithLeadingTrivia(mergedLeading.Value) : newMember,
            await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken,
            mergedLeading.HasValue ? RoslynFormattingHelper.TriviaEditIntent.ReplaceLeading : RoslynFormattingHelper.TriviaEditIntent.PreserveOld);
        if (string.Equals(replacedText, root.ToFullString(), StringComparison.Ordinal))
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                Message = $"// No change: the member already matches the requested declaration ({MemberSnippetParser.DescribeParsedMember(newMember)}).",
                UpdatedText = root.ToFullString()
            };
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Replaced with {MemberSnippetParser.DescribeParsedMember(newMember)}.",
            UpdatedText = replacedText,
            DroppedMembers = droppedMembers.Count > 0 ? droppedMembers : null,
            Warnings = ReplaceWarnings(shadowedLocalFunctionHint)
        };
    }

    /// <summary>
    /// Refuses a Member call whose <paramref name="containerName"/> holds no declaration of <paramref name="memberName"/> while the file
    /// does declare that name elsewhere: throws <see cref="NotFoundException"/> (<see cref="MissingTargetKinds.Member"/>) with typed
    /// candidates. A blank container, or a name the file does not declare, returns (the later resolution reports that miss).
    /// </summary>
    public async Task RequireContainerMatchAsync(FilePathWrapper filePath, string memberName, string? containerName, string operation, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(containerName))
        {
            return;
        }

        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            return;
        }

        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        await RequireContainerMatchCoreAsync(solution, root, sourceText, allNameCandidates, document.FilePath ?? string.Empty, memberName, containerName, operation, cancellationToken);
    }

    private static async Task RequireContainerMatchCoreAsync(Solution solution, SyntaxNode root, SourceText sourceText, List<SyntaxNodeCandidate> allNameCandidates, string filePath, string memberName, string? containerName, string operation, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(containerName) || allNameCandidates.Count == 0)
        {
            return;
        }

        if (SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: false).Count > 0)
        {
            return;
        }

        var (message, candidates) = await SyntaxTargetMessages.BuildContainerMissDetailAsync(solution, root, sourceText, memberName, containerName, filePath,
            ToolCallHint.Call("Member", ("filePath", "{file}"), ("operation", operation), ("memberName", "{member}"), ("containerName", "{container}")),
            methodsOnly: false, includeTypeKinds: true, cancellationToken: cancellationToken);
        throw new NotFoundException(message, MissingTargetKinds.Member, memberName, candidates: candidates);
    }

    /// <summary>
    /// Loads the committed solution and resolves the single member that Member(replace) targets (memberName, container filter and
    /// contextSnippet/lineBefore/lineAfter), shared by <see cref="ReplaceMemberAsync"/> and <see cref="ReplaceMemberWithAdditionsAsync"/>.
    /// The anchor is resolved against the file as it is now, so it can only ever name an existing member, never one being added.
    /// </summary>
    private async Task<(Solution Solution, Document Document, SyntaxNode Root, SyntaxNode Member, string? ShadowedLocalFunctionHint)> ResolveReplaceTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName, bool preferType, CancellationToken cancellationToken)
    {
        // excludeInterfaceMembers: false -- replace must be able to target an interface's own
        // member declaration (e.g. ISolutionProvider.CurrentSolution), not just implementers.
        // See docs/current/blockers/blocking_error_member_replace_interface_notfound.md.
        // No implementation-over-interface preference: an interface member and its implementation of the same
        // name are two candidates, and the caller names one with containerName or contextSnippet.
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Could not read '{filePath}' as a C# syntax tree, so Member cannot replace the member. It may not be a C# document in the loaded solution: check the path with {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()))}, or reload with {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))}.");
        }

        // Local functions are opt-in here; a member or type of the same name in the container wins over them (types count).
        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        await RequireContainerMatchCoreAsync(solution, root, sourceText, allNameCandidates, document.FilePath ?? string.Empty, memberName, containerName, "replace", cancellationToken);
        var memberMatches = SyntaxTargetResolver.FilterByContainingTypeStrict(allNameCandidates
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember))
            .ToList(), containerName);
        var typeMatches = SyntaxTargetResolver.FilterByContainingTypeStrict(allNameCandidates
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList(), containerName);
        // For a type replacement the types alone are the candidates, and containerName may name the type itself.
        var preferredTypes = preferType
            ? SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates
                .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                .ToList(), containerName, preferType: false)
            : [];
        var combined = preferredTypes.Count > 0 ? preferredTypes : memberMatches.Concat(typeMatches).ToList();
        // With a contextSnippet the snippet decides between a local function and its same-named member, so nothing is shadowed.
        var shadowedLocalFunctionHint = contextSnippet != null ? null : SyntaxTargetResolver.BuildShadowedLocalFunctionHint(combined, sourceText);
        var kept = SyntaxTargetResolver.PreferMembersOverLocalFunctions(combined, hasContextSnippet: contextSnippet != null);
        var memberCandidates = preferredTypes.Count > 0 ? preferredTypes : memberMatches.Where(kept.Contains).ToList();
        var resolved = SyntaxTargetResolver.ResolveBySnippetWithWarning(memberCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetMessages.BuildOverloadHintForCandidates(candidates, matches, failureMode, sourceText, document.FilePath ?? string.Empty, "replace", memberName), filePath: document.FilePath ?? string.Empty);
        var member = resolved.Candidate?.Node;
        if (member == null)
        {
            if (memberCandidates.Count == 0 && typeMatches.Count > 0)
            {
                throw new TargetIneligibleException(TypeReplaceRefusalMessage(filePath.ToString(), memberName, typeMatches, sourceText));
            }

            throw new NotFoundException(await MemberNotFoundDetail.BuildAsync(document, root, memberName, containerName, includeHead: true, cancellationToken), MissingTargetKinds.Member, memberName);
        }

        return (solution, document, root, member, shadowedLocalFunctionHint);
    }

    /// <summary>
    /// Refusal text for Member(replace) when the type declaration(s) memberName names cannot be replaced by newMemberSource (it
    /// does not declare the same kind of class or record): per declaration its kind, name, lines and one ready ReplaceRange call (ReplaceSnippet for a one-line declaration). The block runs from the first doc comment, attribute or declaration line through the
    /// declaration's last line, so replacing it leaves no old doc comment or attribute behind.
    /// </summary>
    private static string TypeReplaceRefusalMessage(string filePath, string memberName, IReadOnlyList<SyntaxNodeCandidate> typeMatches, SourceText sourceText)
    {
        // hint-ok: the Member(replace) operation is named in prose in this refusal text; no tool call is built here
        var text = new List<string>
        {
            $"'{memberName}' names a type declaration in '{filePath}', and Member(replace) replaces a type only when newMemberSource declares a class or record of the same kind (struct, interface and enum declarations are not replaced), so nothing was written.",
        };
        foreach (var type in typeMatches)
        {
            var (firstLine, lastLine) = TypeDeclarationLineSpan(type.Node, sourceText);
            var kind = type.Kind.ToString().ToLowerInvariant();
            text.Add($"- {kind} {type.Name}, lines {firstLine + 1}-{lastLine + 1}:");
            if (firstLine == lastLine)
            {
                // ReplaceRange cannot anchor one line (both anchors would be the same), so the declaration's own text is the snippet.
                text.Add("  " + ToolCallHint.Call("ReplaceSnippet", ("action", "apply"), ("filePath", filePath), ("oldContent", type.Node.ToString()), ("newContent", "<replacement source for the declaration>"), ("matchLine", (firstLine + 1).ToString())));
                continue;
            }

            var (firstText, lastText) = RangeAnchorTexts(sourceText, firstLine, lastLine);
            text.Add("  " + ToolCallHint.Call("ReplaceRange", ("filePath", filePath), ("firstLineText", firstText), ("lastLineText", lastText), ("newContent", "<replacement source for the declaration>")));
        }

        return string.Join("\n", text);
    }

    /// <summary>
    /// 0-based inclusive line span of a type declaration: from the first doc comment, attribute or declaration line (blank
    /// lines skipped) through the line holding its last token.
    /// </summary>
    private static (int FirstLine, int LastLine) TypeDeclarationLineSpan(SyntaxNode declaration, SourceText sourceText)
    {
        var lines = sourceText.Lines;
        var firstLine = lines.GetLineFromPosition(declaration.FullSpan.Start).LineNumber;
        while (firstLine < lines.Count - 1 && lines[firstLine].ToString().Trim().Length == 0)
        {
            firstLine++;
        }

        return (firstLine, lines.GetLineFromPosition(declaration.Span.End).LineNumber);
    }

    /// <summary>
    /// firstLineText and lastLineText for a ReplaceRange over the 0-based inclusive lines firstLine..lastLine. The tool matches
    /// anchor lines trimmed of whitespace; firstLineText must match exactly one place in the file, and lastLineText resolves to
    /// the first match starting after firstLineText. Both are extended until they select this block.
    /// </summary>
    private static (string FirstText, string LastText) RangeAnchorTexts(SourceText sourceText, int firstLine, int lastLine)
    {
        var lines = sourceText.Lines.Select(line => line.ToString().Trim()).ToList();
        var firstEnd = firstLine;
        while (firstEnd < lastLine && BlockMatchStarts(lines, firstLine, firstEnd - firstLine + 1, 0).Count > 1)
        {
            firstEnd++;
        }

        var lastStart = lastLine;
        while (lastStart > firstEnd + 1 && BlockMatchStarts(lines, lastStart, lastLine - lastStart + 1, firstEnd + 1)[0] != lastStart)
        {
            lastStart--;
        }

        return (
            string.Join("\n", lines.GetRange(firstLine, firstEnd - firstLine + 1)),
            string.Join("\n", lines.GetRange(lastStart, lastLine - lastStart + 1)));
    }

    /// <summary>Start indexes (at or after searchFrom) where the blockLength lines from blockStart occur in the file.</summary>
    private static List<int> BlockMatchStarts(IReadOnlyList<string> lines, int blockStart, int blockLength, int searchFrom)
    {
        var starts = new List<int>();
        for (var start = searchFrom; start + blockLength <= lines.Count; start++)
        {
            var same = true;
            for (var offset = 0; same && offset < blockLength; offset++)
            {
                same = lines[start + offset] == lines[blockStart + offset];
            }

            if (same)
            {
                starts.Add(start);
            }
        }

        return starts;
    }

    /// <summary>
    /// Member(replace) for a newMemberSource that holds several declarations: exactly one declaration with the target's name AND member
    /// kind replaces the target, and the others are added after it in source order, in one write (one <c>UpdatedText</c>, so one compile
    /// gate and one changeId). Zero or two-plus same-name same-kind declarations are rejected with the multi-declaration message of
    /// <see cref="MemberSnippetParser.DetectMultipleMemberDeclarations"/>. Each declaration keeps the silent-drop guard (a malformed declaration, a stray '}'
    /// or an incomplete member rejects the whole call, nothing is written). A source with zero or one declaration takes the
    /// <see cref="ReplaceMemberAsync"/> path unchanged, so its messages and outcomes are the same as before.
    /// The anchor (contextSnippet/lineBefore/lineAfter) only resolves the target in the file as it is now, so it cannot name an added member.
    /// </summary>
    public async Task<DocumentEditResult> ReplaceMemberWithAdditionsAsync(FilePathWrapper filePath, string memberName, string newSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default)
    {
        var multipleMembersIssue = MemberSnippetParser.DetectMultipleMemberDeclarations(newSource, "replace", memberName);
        if (multipleMembersIssue == null)
        {
            // One declaration, a fragment or unparsable text: the single-declaration path owns the diagnosis and the messages.
            return await ReplaceMemberAsync(filePath, memberName, newSource, contextSnippet, lineBefore, lineAfter, containerName, cancellationToken);
        }

        // A type replacement is one declaration: a source that holds the type beside other declarations is refused.
        if (MemberSnippetParser.TrySplitMemberDeclarations(newSource) is { } typeSiblings
            && typeSiblings.Any(d => d is ClassDeclarationSyntax or RecordDeclarationSyntax && SyntaxTargetResolver.GetMemberName(d) == memberName))
        {
            throw new InvalidArgumentException($"newMemberSource holds {typeSiblings.Count} declarations, one of them the type '{memberName}'. A type replacement takes exactly that one type declaration, so nothing was written.");
        }

        var (solution, document, root, resolvedTarget, shadowedLocalFunctionHint) = await ResolveReplaceTargetAsync(filePath, memberName, contextSnippet, lineBefore, lineAfter, containerName, preferType: false, cancellationToken);

        if (resolvedTarget is LocalFunctionStatementSyntax localTarget)
        {
            throw new InvalidArgumentException($"'{memberName}' is a local function inside {DescribeLocalFunctionOwner(localTarget)}, so extra declarations cannot follow it. newMemberSource must be exactly one local function statement.");
        }

        // Every declaration is parsed and guarded before anything is built, so a bad one rejects the whole call.
        var declarations = MemberSnippetParser.SplitMemberDeclarations(newSource);

        if (resolvedTarget is not MemberDeclarationSyntax target || target.Parent is not TypeDeclarationSyntax container)
        {
            throw new TargetIneligibleException($"'{memberName}' is not a member of a class, struct, record or interface, so additional declarations cannot be added after it. Replace it with one declaration, or add the other declarations with {ToolCallHint.Call("Member", ("operation", "addMember"))}.");
        }

        var targetName = SyntaxTargetResolver.GetMemberName(target);
        var matches = declarations
            .Where(d => d.Kind() == target.Kind() && string.Equals(SyntaxTargetResolver.GetMemberName(d), targetName, StringComparison.Ordinal))
            .ToList();
        if (matches is not [var replacement])
        {
            throw new InvalidArgumentException($"{multipleMembersIssue} Matching: replace-with-additions needs exactly one declaration of kind {target.Kind().ToString().Replace("Declaration", string.Empty)} named '{targetName}' to replace the target, and newMemberSource has {matches.Count}.");
        }

        MultiVariableFieldGuard.RequireSiblingsKept(target, memberName, declarations, filePath.ToString());

        var additions = declarations.Where(d => !ReferenceEquals(d, replacement)).ToList();
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);

        // Step 1: the replacement, formatted exactly as ReplaceMemberAsync does (a doc comment in the source replaces the old one).
        var mergedLeading = MergeLeadingTriviaForReplace(target, replacement);
        var replacedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, target,
            mergedLeading.HasValue ? replacement.WithLeadingTrivia(mergedLeading.Value) : replacement,
            eol, cancellationToken,
            mergedLeading.HasValue ? RoslynFormattingHelper.TriviaEditIntent.ReplaceLeading : RoslynFormattingHelper.TriviaEditIntent.PreserveOld);

        // Step 2: the additions go after the replaced member through the AddMembersAsync insertion path. They are inserted into the
        // text step 1 produced (a document that holds the replacement), so one UpdatedText comes out and the replacement is in place
        // when the additions are bound-checked.
        var replacedSolution = solution.WithDocumentText(document.Id, SourceText.From(replacedText));
        var replacedDocument = replacedSolution.GetDocument(document.Id)!;
        var replacedRoot = await replacedDocument.GetSyntaxRootAsync(cancellationToken);
        var targetIndex = container.Members.IndexOf(target);
        var replacedContainerMatches = replacedRoot?.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(t => t.SpanStart == container.SpanStart && t.Kind() == container.Kind() && t.Identifier.ValueText == container.Identifier.ValueText)
            .ToList() ?? new List<TypeDeclarationSyntax>();
        var replacedContainer = NameTargetLookup.RequireSingle(replacedContainerMatches, "type", container.Identifier.ValueText);
        if (replacedRoot == null || replacedContainer == null || targetIndex < 0 || replacedContainer.Members.Count != container.Members.Count)
        {
            throw new InvalidOperationException($"ReplaceMemberWithAdditionsAsync: could not locate '{container.Identifier.ValueText}' after replacing '{memberName}'; nothing was written. This is a bug in the replace-with-additions path.");
        }

        var insertIndex = targetIndex + 1;
        var updatedText = await RoslynFormattingHelper.InsertMemberDeclarationsAndFormatInsertionAsync(replacedDocument, replacedRoot, replacedContainer, insertIndex, additions, eol, cancellationToken);

        // The binding check covers what the additions can capture. It only matters when an added name already exists somewhere in the
        // solution as it is now (a name absent there has no existing call to capture, and the replaced member's own calls to a new
        // helper are the point of the call). The replaced text is the baseline so the replacement itself is not compared.
        var addedNames = additions.Select(AddMemberCallBindingCheck.CheckedNameOf).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        foreach (var addedName in addedNames)
        {
            if (await AddMemberCallBindingCheck.NameAppearsAsync(solution, addedName, cancellationToken))
            {
                await AddMemberCallBindingCheck.RequireKeepsBindingsAsync(replacedSolution, replacedDocument, replacedContainer, additions, insertIndex, updatedText, cancellationToken);
                break;
            }
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Replaced with {MemberSnippetParser.DescribeParsedMember(replacement)}; added {MemberSnippetParser.DescribeAddedMembers(additions)} after it.",
            UpdatedText = updatedText,
            Warnings = ReplaceWarnings(shadowedLocalFunctionHint)
        };
    }

    // Leading trivia for a replace whose newMemberSource carries a doc comment, or null to keep the old trivia (PreserveOld).
    private static SyntaxTriviaList? MergeLeadingTriviaForReplace(SyntaxNode oldNode, SyntaxNode newNode)
    {
        static bool IsDocComment(SyntaxTrivia trivia) =>
            trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

        var newLeading = newNode.GetLeadingTrivia().ToList();
        var newDocStart = newLeading.FindIndex(IsDocComment);
        if (newDocStart < 0)
        {
            return null;
        }

        var oldLeading = oldNode.GetLeadingTrivia().ToList();
        var oldDocStart = oldLeading.FindIndex(IsDocComment);
        var keepCount = oldDocStart >= 0 ? oldDocStart : oldLeading.Count;
        if (oldDocStart < 0)
        {
            // No old doc comment: drop only the final indentation, keeping blank lines and comments.
            while (keepCount > 0 && oldLeading[keepCount - 1].IsKind(SyntaxKind.WhitespaceTrivia))
            {
                keepCount--;
            }
        }

        // Directives in the dropped part (e.g. #region/#endregion) would be lost with it, so keep the old trivia instead.
        if (oldLeading.Skip(keepCount).Any(trivia => trivia.IsDirective))
        {
            return null;
        }

        return SyntaxFactory.TriviaList(oldLeading.Take(keepCount).Concat(newLeading.Skip(newDocStart)));
    }

    /// <summary>Adds one or more member declarations in one write: all new members are inserted together and bound-checked once.</summary>
    public async Task<DocumentEditResult> AddMembersAsync(FilePathWrapper filePath, string containerName, string newMemberSource, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException("Cannot parse file.");
        }

        BaseTypeDeclarationSyntax? container = null;
        var typeCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, containerName, cancellationToken)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
            .ToList();
        container = SyntaxTargetResolver.ResolveBySnippetOrThrow(typeCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode))?.Node as BaseTypeDeclarationSyntax;

        if (container == null)
        {
            throw new NotFoundException(await SyntaxTargetMessages.BuildContainerNotFoundMessageAsync(solution, root, containerName, cancellationToken), MissingTargetKinds.Type, containerName);
        }

        if (container is EnumDeclarationSyntax)
        {
            throw new TargetIneligibleException($"Cannot add a member to enum \"{containerName}\" via AddMember: enum members " +
                "are not MemberDeclarationSyntax and use comma-separated syntax, not this method's " +
                "member grammar. Use ModifyEnumAsync instead.");
        }

        if (container is not TypeDeclarationSyntax typeContainer)
        {
            throw new NotSupportedException(
                $"AddMembersAsync: unhandled container type {container.GetType().Name} for \"{containerName}\". " +
                "This is a bug - every BaseTypeDeclarationSyntax subtype must resolve to a TypeDeclarationSyntax here; " +
                "silently returning the container unchanged would falsely report success.");
        }

        var newMembers = MemberSnippetParser.ParseNewMemberDeclarations(newMemberSource);
        var addedDescription = MemberSnippetParser.DescribeAddedMembers(newMembers);
        var updatedText = await RoslynFormattingHelper.InsertMemberDeclarationsAndFormatInsertionAsync(document, root!, typeContainer, typeContainer.Members.Count, newMembers, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        await AddMemberCallBindingCheck.RequireKeepsBindingsAsync(solution, document, typeContainer, newMembers, typeContainer.Members.Count, updatedText, cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Added {addedDescription}.",
            UpdatedText = updatedText
        };
    }

    /// <summary>
    /// Adds a brand-new top-level type declaration (enum/class/record/struct/interface) to a file,
    /// for the case AddMembersAsync can't handle: there is no existing BaseTypeDeclarationSyntax to
    /// target because the type being added doesn't exist yet. It resolves to the file's namespace
    /// (NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax) when namespaceName is
    /// null and exactly one namespace is present, or to the CompilationUnitSyntax itself for a file
    /// with no namespace (global namespace). If the file has multiple namespaces and namespaceName
    /// wasn't given, that's ambiguous and reported as such rather than guessed.
    /// </summary>
    public async Task<DocumentEditResult> AddTopLevelTypeAsync(FilePathWrapper filePath, string newTypeSource, string? namespaceName = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        if (root == null)
        {
            throw new InvalidArgumentException("Cannot parse file.");
        }

        var newType = SyntaxFactory.ParseMemberDeclaration(newTypeSource);
        if (newType is not BaseTypeDeclarationSyntax)
        {
            throw new InvalidArgumentException(newType == null ? "Failed to parse new type." : "newTypeSource did not parse as a type declaration (enum/class/record/struct/interface).");
        }

        var trailingIssue = MemberSnippetParser.DetectTrailingUnparsedDeclaration(newTypeSource, newType);
        if (trailingIssue != null)
        {
            throw new InvalidArgumentException($"newTypeSource is invalid: {trailingIssue}");
        }

        //newType = newType.WithAddedByComment("AddTopLevelType");

        var namespaces = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().ToList();
        BaseNamespaceDeclarationSyntax? targetNamespace;
        if (namespaceName != null)
        {
            targetNamespace = namespaces.FirstInOrderOrDefault(n => n.Name.ToString() == namespaceName);
            if (targetNamespace == null)
            {
                throw MemberRefactoringNotFound.Namespace(namespaceName, root, filePath.ToString());
            }
        }
        else if (namespaces.Count <= 1)
        {
            targetNamespace = namespaces.FirstInOrderOrDefault();
        }
        else
        {
            // TODO: not a lookup miss: several namespaces and no namespaceName is an ambiguous target but is coded NotFound; code it Ambiguous or InvalidArgument (a tool-level branch on the code may depend on it)
            throw new NotFoundException($"File has {namespaces.Count} namespaces ({string.Join(", ", namespaces.Select(n => n.Name.ToString()))}); pass namespaceName to disambiguate.", MissingTargetKinds.Namespace);
        }

        if (targetNamespace != null)
        {
            var newNamespace = targetNamespace.AddMembers(newType);
            return new DocumentEditResult
            {
                Outcome = EditOutcome.Modified,
                FilePath = filePath,
                Message = $"// Added {MemberSnippetParser.DescribeParsedMember(newType)}.",
                UpdatedText = await RoslynFormattingHelper.ReplaceNodeAndFormatReplacementAsync(document, root, targetNamespace, newNamespace, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken)
            };
        }

        // No namespace in the file at all -> append directly to the compilation unit.
        // ReplaceNodeAndFormatReplacementAsync needs oldNode to be a strict descendant of the tracked root,
        // which the root itself never is, so format the freshly-built root directly instead.
        var newRoot = root.AddMembers(newType.WithAdditionalAnnotations(Formatter.Annotation));
        var formattedDoc = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = $"// Added {MemberSnippetParser.DescribeParsedMember(newType)}.",
            UpdatedText = (await formattedDoc.GetTextAsync(cancellationToken)).ToString()
        };
    }

    public async Task<DocumentEditResult> RemoveMemberAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, Func<string, bool>? isToolActive = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        // excludeInterfaceMembers: false -- remove must be able to target an interface's own member declaration.
        // No implementation-over-interface preference: an interface member and its implementation of the same name are two
        // candidates and the caller names one with containerName or contextSnippet. Same for a type and its own constructor
        // (preferredTarget picks one).
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            throw new InvalidArgumentException($"Could not read '{filePath}' as a C# syntax tree, so Member cannot remove the member. It may not be a C# document in the loaded solution: check the path with {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()))}, or reload with {ToolCallHint.Call("LoadSolution", ("forceReload", "true"))}.");
        }

        SyntaxNode? member;
        List<SyntaxNodeCandidate>? typeKindCandidatesForHint = null;
        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        await RequireContainerMatchCoreAsync(solution, root, sourceText, allNameCandidates, document.FilePath ?? string.Empty, memberName, containerName, "remove", cancellationToken);
        RequireDeclaredConstructor(allNameCandidates, memberName, containerName, preferredTarget);
        var (removalCandidates, shadowedLocalFunctionHint) = BuildRemovalCandidates(allNameCandidates, containerName, sourceText, preferredTarget, hasContextSnippet: contextSnippet != null, requireExplicitClassInFile: document.FilePath ?? string.Empty, memberName: memberName);
        member = SyntaxTargetResolver.ResolveBySnippetOrThrow(removalCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => BuildRemovalHint(candidates, matches, failureMode, sourceText, document.FilePath ?? string.Empty, memberName),
            filePath: document.FilePath ?? string.Empty)?.Node;

        // A type picked among the removal candidates (preferredTarget: class, or a snippet on the type's own line) is deleted
        // through SafeDeleteSymbolAsync, like a type-only name below.
        if (member is BaseTypeDeclarationSyntax pickedType)
        {
            var deletedPicked = await TryDeleteTypeAsync(document, pickedType, filePath, cancellationToken);
            if (deletedPicked != null)
            {
                return deletedPicked;
            }

            member = null;
        }

        // Member(remove) operates on class-level members here; type-level declarations are routed in the member == null
        // branch below: Class/Interface/Struct/Record/Enum go to StructuralRefinementEngine.SafeDeleteSymbolAsync
        // (EnumMember is still refused); see docs/current/blockers/blocking_error_member_remove_skipprecheck_targetnotfound_ambiguous_symbol.md.
        // When the exclusion is *why* nothing resolved, surface that explicitly instead of the generic "Member not found".
        if (member == null)
        {
            typeKindCandidatesForHint = allNameCandidates
                .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember)
                .ToList();
        }

        if (member == null)
        {
            if (typeKindCandidatesForHint is { Count: > 0 })
            {
                var deletableTypeCandidates = typeKindCandidatesForHint
                    .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum)
                    .ToList();
                if (deletableTypeCandidates.Count > 0)
                {
                    var deletableNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(
                        SyntaxTargetResolver.FilterByContainerKeepingNamedType(deletableTypeCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class),
                        sourceText, contextSnippet, lineBefore, lineAfter,
                        (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode),
                        filePath: document.FilePath ?? string.Empty)?.Node;
                    if (deletableNode != null)
                    {
                        var deleted = await TryDeleteTypeAsync(document, deletableNode, filePath, cancellationToken);
                        if (deleted != null)
                        {
                            return deleted;
                        }
                    }
                }

                var kindNames = string.Join(", ", typeKindCandidatesForHint.Select(c => c.Kind).Distinct());
                var typeRemovalHints = new List<string>();
                if (isToolActive?.Invoke("DeleteUnusedSymbol") == true)
                    typeRemovalHints.Add($"use {ToolCallHint.Call("DeleteUnusedSymbol")}");
                if (isToolActive?.Invoke("ReplaceSnippet") == true)
                    typeRemovalHints.Add($"edit the file's raw text with {ToolCallHint.Call("ReplaceSnippet")}");
                if (isToolActive?.Invoke("ApplyDiff") == true)
                    typeRemovalHints.Add($"edit the file's raw text with {ToolCallHint.Call("ApplyDiff")}");
                var typeRemovalHint = typeRemovalHints.Count == 0
                    ? "To remove an unreferenced type declaration, edit the file directly with the tools available to you."
                    : $"To remove an unreferenced type declaration, {string.Join(" or ", typeRemovalHints)}.";
                throw new NotFoundException($"'{memberName}' is a type-level declaration ({kindNames}) that Member(remove) could not delete here. " +
                    "Member(remove) deletes classes, interfaces, structs, records and enums that resolve to a symbol in the loaded solution, " +
                    $"but it cannot delete an enum member through this route: remove one with {ToolCallHint.Call("ModifyEnum")} instead. " +
                    typeRemovalHint, MissingTargetKinds.Member, memberName); // hint-ok: Member(remove) in the message above is prose describing the operation, not a call to make
            }

            throw new NotFoundException(await MemberNotFoundDetail.BuildAsync(document, root, memberName, containerName, includeHead: true, cancellationToken), MissingTargetKinds.Member, memberName);
        }

        MultiVariableFieldGuard.RequireSiblingsKept(member, memberName, [], filePath.ToString());

        // Check for usages using SymbolFinder before removing
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel != null)
        {
            // A field or field-like event declaration has no symbol of its own; its variables do.
            IEnumerable<SyntaxNode> declaringNodes = member is BaseFieldDeclarationSyntax fieldMember ? fieldMember.Declaration.Variables : [member];
            foreach (var symbol in declaringNodes.Select(node => semanticModel.GetDeclaredSymbol(node, cancellationToken)).OfType<ISymbol>())
            {
                var references = await Microsoft.CodeAnalysis.FindSymbols.SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
                // Self-references inside the removed member's own span (e.g. a recursive helper) do not block its removal.
                var memberTree = member.SyntaxTree;
                var memberSpan = member.Span;
                var usageLocations = references.SelectMany(r => r.Locations).Where(l =>
                    !(l.Location.SourceTree == memberTree && memberSpan.Contains(l.Location.SourceSpan))).ToList();
                var usageCount = usageLocations.Count;
                if (usageCount > 0 && member is LocalFunctionStatementSyntax usedLocalFunction)
                {
                    // Search cannot resolve a local function by name, so the usage lines go in the message instead of a
                    // Search(mode: references) hint; a local function's usages are all in its enclosing member, this file.
                    const int maxListedLines = 10;
                    var usageLines = usageLocations
                        .Select(l => l.Location.GetLineSpan().StartLinePosition.Line + 1)
                        .Distinct()
                        .OrderBy(line => line)
                        .ToList();
                    var listedLines = string.Join(", ", usageLines.Take(maxListedLines));
                    var moreLines = usageLines.Count > maxListedLines ? $" and {usageLines.Count - maxListedLines} more" : string.Empty;
                    throw new TargetIneligibleException($"Cannot remove local function '{memberName}' inside {DescribeLocalFunctionOwner(usedLocalFunction)} - it has {usageCount} usages (semantic references), at {(usageLines.Count == 1 ? "line" : "lines")} {listedLines}{moreLines} of this file. Update or remove those usages, then retry.");
                }

                if (usageCount > 0)
                {
                    throw new TargetIneligibleException($"Cannot remove member '{memberName}' - it has {usageCount} usages in the solution (counted as semantic references by SymbolFinder, so a doc-comment cref counts). Call {ToolCallHint.Call("Search", ("mode", "references"), ("query", memberName))} to list them, update or remove those usages, then retry.");
                }
            }
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Member removed.",
            Warnings = shadowedLocalFunctionHint is null ? null : new[] { shadowedLocalFunctionHint },
            UpdatedText = await RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(document, root, member, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken: cancellationToken)
        };
    }

    /// <summary>
    /// Member(remove, memberNames): removes several class-level members of one file in one edit. References between members
    /// of the set, doc-comment crefs included, do not count as usages. Every name resolves before anything is removed; a
    /// name that does not resolve to exactly one removable member, or a member used from outside the set, refuses the whole
    /// call with <see cref="MemberRemovalBlocker"/> rows in StructuredDetail.
    /// </summary>
    /// <param name="findImplementations">The implementations of the declaration at a span of this file; null skips that check.</param>
    public async Task<DocumentEditResult> RemoveMemberSetAsync(FilePathWrapper filePath, IReadOnlyList<string> memberNames, string? containerName, Func<TextSpan, Task<List<ImplementationInfo>>>? findImplementations = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (root == null || sourceText == null || semanticModel == null)
        {
            throw new InvalidArgumentException($"Could not read '{filePath}' as a C# syntax tree, so Member cannot remove the members. It may not be a C# document in the loaded solution: check the path with {ToolCallHint.Call("ReadFile", ("filePath", filePath.ToString()))}.");
        }

        var documentPath = document.FilePath ?? string.Empty;
        var targets = new Dictionary<MemberDeclarationSyntax, string>();
        var requested = new HashSet<string>(memberNames, StringComparer.Ordinal);
        var blockers = new List<MemberRemovalBlocker>();
        var facts = new List<string>();
        var inContainer = string.IsNullOrWhiteSpace(containerName) ? string.Empty : $" in container '{containerName}'";
        foreach (var name in memberNames.Distinct(StringComparer.Ordinal))
        {
            var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, name, cancellationToken, includeLocalFunctions: true);
            var (candidates, _) = BuildRemovalCandidates(allNameCandidates, containerName, sourceText, preferredTarget: null);
            if (candidates.Count > 1)
            {
                var lines = candidates.Select(c => LineOf(c.Node)).OrderBy(l => l).ToList();
                blockers.AddRange(lines.Select(l => new MemberRemovalBlocker(name, MemberRemovalCause.Ambiguous, documentPath, l)));
                // TODO: memberNames cannot select one overload; a set holding an overloaded name is refused.
                facts.Add($"'{name}' matches {candidates.Count} declarations (lines {string.Join(", ", lines)}); memberNames cannot select one, a Member(remove) with memberName and contextSnippet can."); // hint-ok: names the single-member route in prose; a ready call would need a snippet per overload
            }
            else if (candidates.Count == 1 && candidates.ExactlyOne().Node is MemberDeclarationSyntax declaration and not (BaseTypeDeclarationSyntax or EnumMemberDeclarationSyntax))
            {
                targets.TryAdd(declaration, name);
            }
            else if (SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: false).Count > 0)
            {
                // TODO: types, enum members and local functions are not removable as part of a set.
                blockers.Add(new MemberRemovalBlocker(name, MemberRemovalCause.UnsupportedShape, documentPath));
                facts.Add($"'{name}' is a type, enum member or local function; memberNames removes class-level members only.");
            }
            else
            {
                blockers.Add(new MemberRemovalBlocker(name, MemberRemovalCause.NotFound));
                facts.Add($"'{name}' is not declared{inContainer} in this file.");
            }
        }

        ThrowIfBlocked();

        foreach (var (declaration, name) in targets)
        {
            // A multi-variable field goes only when the set names every one of its variables.
            if (declaration is BaseFieldDeclarationSyntax field && field.Declaration.Variables.Any(v => !requested.Contains(v.Identifier.Text)))
            {
                MultiVariableFieldGuard.RequireSiblingsKept(declaration, name, [], filePath.ToString());
            }
        }

        foreach (var (declaration, name) in targets)
        {
            IEnumerable<SyntaxNode> declaringNodes = declaration is BaseFieldDeclarationSyntax fieldMember ? fieldMember.Declaration.Variables : [declaration];
            var outside = new SortedSet<(string Path, int Line)>();
            foreach (var symbol in declaringNodes.Select(node => semanticModel.GetDeclaredSymbol(node, cancellationToken)).OfType<ISymbol>())
            {
                var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
                // FullSpan, not Span: a removed member's doc comment goes with it, so a cref there is inside the set too.
                foreach (var location in references.SelectMany(r => r.Locations).Select(l => l.Location))
                {
                    if (location.SourceTree == root.SyntaxTree && targets.Keys.Any(t => t.FullSpan.Contains(location.SourceSpan)))
                    {
                        continue;
                    }

                    outside.Add((location.SourceTree?.FilePath ?? string.Empty, location.GetLineSpan().StartLinePosition.Line + 1));
                }
            }

            if (outside.Count > 0)
            {
                AddUses(name, MemberRemovalCause.Referenced, outside.ToList());
            }
        }

        if (findImplementations != null)
        {
            var removedLines = targets.Keys.Select(t => t.GetLocation().GetLineSpan()).ToList();
            foreach (var (declaration, name) in targets)
            {
                var implementations = await findImplementations(declaration.Span);
                var outside = implementations
                    .Where(i => !(string.Equals(i.FilePath, documentPath, StringComparison.OrdinalIgnoreCase)
                        && removedLines.Any(s => i.Line >= s.StartLinePosition.Line + 1 && i.Line <= s.EndLinePosition.Line + 1)))
                    .Select(i => (Path: i.FilePath ?? string.Empty, Line: i.Line ?? 0))
                    .ToList();
                if (outside.Count > 0)
                {
                    AddUses(name, MemberRemovalCause.Implemented, outside);
                }
            }
        }

        ThrowIfBlocked();

        // One removal at a time, last declaration first: the pre-order index of every earlier member stays valid.
        var eol = await _workspaceManager.ResolveEolAsync(document, cancellationToken);
        var members = root.DescendantNodes().OfType<MemberDeclarationSyntax>().ToList();
        var ordinals = targets.Keys.Select(t => members.IndexOf(t)).OrderByDescending(i => i).ToList();
        var current = document;
        var currentRoot = root;
        var text = sourceText.ToString();
        foreach (var ordinal in ordinals)
        {
            var node = currentRoot.DescendantNodes().OfType<MemberDeclarationSyntax>().ToList()[ordinal];
            text = await RoslynFormattingHelper.RemoveNodePreservingTriviaAsync(current, currentRoot, node, eol, cancellationToken: cancellationToken);
            current = current.WithText(SourceText.From(text, sourceText.Encoding));
            currentRoot = await current.GetSyntaxRootAsync(cancellationToken)
                ?? throw new InvalidOperationException($"No syntax root for '{filePath}' after a removal.");
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            Message = "// Members removed.",
            UpdatedText = text
        };

        int LineOf(SyntaxNode node) => sourceText.Lines.GetLineFromPosition(node.SpanStart).LineNumber + 1;

        void AddUses(string name, MemberRemovalCause cause, IReadOnlyList<(string Path, int Line)> uses)
        {
            const int maxRows = 10;
            blockers.AddRange(uses.Take(maxRows).Select(u => new MemberRemovalBlocker(name, cause, u.Path, u.Line)));
            var listed = string.Join(", ", uses.Take(maxRows).Select(u => $"{Path.GetFileName(u.Path)}:{u.Line}"));
            var more = uses.Count > maxRows ? $" and {uses.Count - maxRows} more" : string.Empty;
            var what = cause == MemberRemovalCause.Referenced ? "used (semantic references, doc-comment crefs included)" : "implemented or overridden";
            facts.Add($"'{name}' is {what} outside the set at {listed}{more}.");
        }

        void ThrowIfBlocked()
        {
            if (blockers.Count == 0)
            {
                return;
            }

            var message = $"Member: nothing was removed. {string.Join(" ", facts)}";
            var detail = blockers.Cast<object>().ToList();
            if (blockers.Any(b => b.Cause == MemberRemovalCause.NotFound))
            {
                throw new NotFoundException(message, MissingTargetKinds.Member) { StructuredDetail = detail };
            }

            if (blockers.Any(b => b.Cause == MemberRemovalCause.Ambiguous))
            {
                throw new AmbiguousTargetException(message) { StructuredDetail = detail };
            }

            throw new TargetIneligibleException(message) { StructuredDetail = detail };
        }
    }

    private async Task<DocumentEditResult?> TryDeleteTypeAsync(Document document, SyntaxNode typeNode, FilePathWrapper filePath, CancellationToken cancellationToken)
    {
        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var typeSymbol = semanticModel?.GetDeclaredSymbol(typeNode, cancellationToken);
        return typeSymbol == null ? null : await _structuralRefinementEngine.SafeDeleteSymbolAsync(filePath, typeSymbol, typeNode, cancellationToken);
    }

    /// <summary>
    /// The snippet hint for a removal, plus the next step when a type and its own constructor are both candidates.
    /// </summary>
    private static string BuildRemovalHint(List<SyntaxNodeCandidate> candidates, List<int> matches, string failureMode, SourceText sourceText, string filePath, string memberName)
    {
        var hint = SyntaxTargetMessages.BuildOverloadHintForCandidates(candidates, matches, failureMode, sourceText, filePath, "remove", memberName);
        if (failureMode == "ambiguous" && candidates.Any(c => c.Kind == CandidateKind.Constructor) && candidates.Any(c => IsTypeKind(c.Kind)))
        {
            hint += $" Type '{memberName}' and its constructor both match; preferredTarget: class or preferredTarget: constructor selects one.";
        }

        return hint;
    }

    /// <summary>
    /// D38: <c>preferredTarget: constructor</c> where a type of that name passes the container filter and no constructor does
    /// throws <see cref="NotFoundException"/> (<see cref="MissingTargetKinds.Constructor"/>) naming the type. Any other
    /// preference, or no matching type, returns.
    /// </summary>
    internal static void RequireDeclaredConstructor(List<SyntaxNodeCandidate> allNameCandidates, string memberName, string? containerName, PreferredTarget? preferredTarget, string toolName = "Member", string operation = "remove", string nameParameter = "memberName")
    {
        if (preferredTarget != PreferredTarget.constructor)
        {
            return;
        }

        var filtered = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: false);
        if (filtered.Any(c => c.Kind == CandidateKind.Constructor))
        {
            return;
        }

        var type = filtered.FirstInOrderOrDefault(c => IsTypeKind(c.Kind));
        if (type is null)
        {
            return;
        }

        var declaresConstructor = type.Node is TypeDeclarationSyntax typeDeclaration && typeDeclaration.Members.OfType<ConstructorDeclarationSyntax>().Any();
        var why = declaresConstructor
            ? $"it declares a constructor, but containerName filtered it out (the constructor's container is the type name '{type.Name}')"
            : "it declares no constructor";
        var next = ToolCallHint.Call(toolName, ("operation", operation), (nameParameter, memberName), ("preferredTarget", "class"));
        throw new NotFoundException(
            $"No constructor '{memberName}' was found: type '{type.Name}' matches the name and container, but {why}. {next} targets the type.",
            MissingTargetKinds.Constructor, memberName);
    }

    /// <summary>
    /// The one node Member(remove) would remove, resolved with the call's snippets exactly as <see cref="RemoveMemberAsync"/> does, plus the
    /// enum members of that name (a snippet on an enum member's line must reach it) and the deletable types when no member candidate
    /// exists (a snippet on the type's line must reach it). Order: members, enum members, types. Throws NotFound for a container that holds
    /// no declaration of the name, NotFound for <c>preferredTarget: constructor</c> without a declared constructor, Ambiguous for
    /// several candidates without a selector; returns null when the set is empty.
    /// </summary>
    public async Task<SyntaxNode?> RequireRemovalTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet, string? lineBefore, string? lineAfter, string? containerName, PreferredTarget? preferredTarget = null, CancellationToken cancellationToken = default)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            return null;
        }

        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        await RequireContainerMatchCoreAsync(solution, root, sourceText, allNameCandidates, document.FilePath ?? string.Empty, memberName, containerName, "remove", cancellationToken);
        RequireDeclaredConstructor(allNameCandidates, memberName, containerName, preferredTarget);

        var (removalCandidates, _) = BuildRemovalCandidates(allNameCandidates, containerName, sourceText, preferredTarget, hasContextSnippet: contextSnippet != null, requireExplicitClassInFile: document.FilePath ?? string.Empty, memberName: memberName);
        var filtered = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class);
        var memberCandidates = removalCandidates.Where(c => !IsTypeKind(c.Kind)).ToList();
        var typeCandidates = removalCandidates.Where(c => IsTypeKind(c.Kind)).ToList();
        if (memberCandidates.Count == 0)
        {
            typeCandidates.AddRange(filtered.Where(c => IsTypeKind(c.Kind) && !typeCandidates.Contains(c)));
        }

        var targets = memberCandidates
            .Concat(filtered.Where(c => c.Kind == CandidateKind.EnumMember))
            .Concat(typeCandidates)
            .ToList();
        return SyntaxTargetResolver.ResolveBySnippetOrThrow(targets, sourceText, contextSnippet, lineBefore, lineAfter,
            (candidates, matches, failureMode) => BuildRemovalHint(candidates, matches, failureMode, sourceText, document.FilePath ?? string.Empty, memberName),
            filePath: document.FilePath ?? string.Empty)?.Node;
    }

    /// <summary>
    /// True when RemoveMemberAsync would route <paramref name="memberName"/> to StructuralRefinementEngine.SafeDeleteSymbolAsync:
    /// no class-level member candidate survives the same filtering RemoveMemberAsync applies, and at least one
    /// Class/Interface/Struct/Record/Enum declaration of that name does. The tool layer uses this to skip its member-oriented
    /// caller/implementation precheck, since the type route has its own usage check. Never throws; false when the file or name does not resolve.
    /// </summary>
    public async Task<bool> IsTypeRemovalTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
            return false;
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
            return false;

        try
        {
            var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken);
            RequireDeclaredConstructor(allNameCandidates, memberName, containerName, preferredTarget);
            var (removalCandidates, _) = BuildRemovalCandidates(allNameCandidates, containerName, sourceText, preferredTarget);
            if (removalCandidates.Count > 0)
            {
                // A member candidate wins unless the snippet or preferredTarget resolves the type (a type beside its own constructor).
                var node = SyntaxTargetResolver.ResolveBySnippetOrThrow(removalCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                    (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode),
                    filePath: document.FilePath ?? string.Empty)?.Node;
                return node is BaseTypeDeclarationSyntax;
            }

            var deletableTypeCandidates = allNameCandidates.Where(c => IsTypeKind(c.Kind)).ToList();
            return SyntaxTargetResolver.FilterByContainerKeepingNamedType(deletableTypeCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class).Count > 0;
        }
        catch (SentinelException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when RemoveMemberAsync would remove a local function for <paramref name="memberName"/>: the same candidate
    /// filtering and local-function precedence, and the chosen node is a LocalFunctionStatementSyntax. The tool layer
    /// uses this to skip its name-based caller/implementation precheck and to opt the post-removal lookup into local
    /// functions. Never throws; false when the file or name does not resolve.
    /// </summary>
    public async Task<bool> IsLocalFunctionRemovalTargetAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default, PreferredTarget? preferredTarget = null)
    {
        // READCHOKEPOINT-CAST: see FormatDocumentAsync above for rationale (40-site constructor cascade avoided).
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
            return false;
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
            return false;

        var allNameCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: true);
        var (removalCandidates, _) = BuildRemovalCandidates(allNameCandidates, containerName, sourceText, preferredTarget);
        if (removalCandidates.Count == 0)
            return false;
        try
        {
            var node = SyntaxTargetResolver.ResolveBySnippetOrThrow(removalCandidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode),
                filePath: document.FilePath ?? string.Empty)?.Node;
            return node is LocalFunctionStatementSyntax;
        }
        catch (SentinelException)
        {
            return false;
        }
    }

    internal static bool IsTypeKind(CandidateKind kind) =>
        kind is CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum;

    /// <summary>
    /// The candidates RemoveMemberAsync chooses from: the name candidates narrowed to the container (exact match; a container
    /// naming a type also keeps that type), split into members and types. A type is a candidate only beside its own
    /// constructor (<see cref="SyntaxTargetResolver.IncludeOwnTypeBesideConstructors"/>); a type with no member candidate is left to the
    /// type-deletion path. When both a type and a constructor remain, <c>class</c> keeps the types, <c>constructor</c> the
    /// constructors and null both. A local function yields to any member or type of the same name; the shadowed-local-function hint
    /// is built before that precedence is applied (null when none was shadowed).
    /// </summary>
    private static (List<SyntaxNodeCandidate> Candidates, string? ShadowedLocalFunctionHint) BuildRemovalCandidates(List<SyntaxNodeCandidate> allNameCandidates, string? containerName, SourceText sourceText, PreferredTarget? preferredTarget, bool hasContextSnippet = false, string? requireExplicitClassInFile = null, string memberName = "")
    {
        var filtered = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allNameCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class);
        var memberMatches = filtered.Where(c => !IsTypeKind(c.Kind) && c.Kind != CandidateKind.EnumMember).ToList();
        var typeMatches = filtered.Where(c => IsTypeKind(c.Kind)).ToList();
        if (requireExplicitClassInFile is not null && preferredTarget == PreferredTarget.@class)
        {
            // Write paths only (the boolean-predicate callers leave requireExplicitClassInFile null): an explicit class is a filter, never a fallback.
            SyntaxTargetResolver.RequireTypeForExplicitClass(filtered, sourceText, requireExplicitClassInFile, memberName, "Member", "remove", "memberName");
        }

        var shadowedHint = hasContextSnippet ? null : SyntaxTargetResolver.BuildShadowedLocalFunctionHint(memberMatches.Concat(typeMatches).ToList(), sourceText);
        var kept = SyntaxTargetResolver.PreferMembersOverLocalFunctions(memberMatches.Concat(typeMatches).ToList(), hasContextSnippet);
        var candidates = SyntaxTargetResolver.IncludeOwnTypeBesideConstructors(memberMatches.Where(kept.Contains).ToList(), typeMatches);
        if (candidates.Any(c => c.Kind == CandidateKind.Constructor) && candidates.Any(c => IsTypeKind(c.Kind)))
        {
            candidates = preferredTarget switch
            {
                PreferredTarget.@class => candidates.Where(c => c.Kind != CandidateKind.Constructor).ToList(),
                PreferredTarget.constructor => candidates.Where(c => !IsTypeKind(c.Kind)).ToList(),
                _ => candidates,
            };
        }

        return (candidates, shadowedHint);
    }

    /// <summary>
    /// Repeats the name lookup used by RemoveMemberAsync against the committed document after a
    /// removal. Returns false when the lookup finds no declaration (removed), true when a
    /// declaration still resolves (possibly an overload or another same-named member), or null
    /// when the check cannot run. Uses all candidate kinds so removed type declarations are seen. An ambiguous lookup (several same-named declarations) counts as still present.
    /// </summary>
    public async Task<bool?> IsDeclarationStillPresentAsync(FilePathWrapper filePath, string memberName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, string? containerName = null, CancellationToken cancellationToken = default, bool includeLocalFunctions = false, PreferredTarget? preferredTarget = null)
    {
        var solution = await ((IWorkspaceReader)_workspaceManager).GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.FindDocumentOrNull(solution, filePath);
        if (document == null)
        {
            return null;
        }

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        var sourceText = await document.GetTextAsync(cancellationToken);
        if (root == null || sourceText == null)
        {
            return null;
        }

        try
        {
            var allCandidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, memberName, cancellationToken, includeLocalFunctions: includeLocalFunctions);
            var filtered = SyntaxTargetResolver.FilterByContainerKeepingNamedType(allCandidates, containerName, preferType: preferredTarget == PreferredTarget.@class);
            if (preferredTarget == PreferredTarget.constructor)
            {
                // Removing a constructor: the type that still carries its name is not the removed declaration.
                filtered = filtered.Where(c => !IsTypeKind(c.Kind)).ToList();
            }

            if (includeLocalFunctions)
            {
                // Same precedence as RemoveMemberAsync: a surviving member or type of that name hides a local function.
                filtered = SyntaxTargetResolver.PreferMembersOverLocalFunctions(filtered);
            }
            var node = SyntaxTargetResolver.ResolveBySnippetOrThrow(filtered, sourceText, contextSnippet, lineBefore, lineAfter,
                (candidates, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(candidates, matches, failureMode),
                filePath: document.FilePath ?? string.Empty)?.Node;
            return node != null;
        }
        catch (AmbiguousTargetException)
        {
            return true;
        }
        catch (SentinelException)
        {
            return false;
        }
    }

    /// <summary>
    /// Converts a parameterless method to a get-only expression-bodied property and rewrites every M() in the
    /// solution (and cref="M()") to M. Writes nothing: <see cref="DocumentEditResult.Changes"/> holds the new text of
    /// every affected file. Anything that cannot be rewritten correctly is refused as TargetIneligible.
    /// Several methods of that name in the file are refused as Ambiguous, with their candidates, unless
    /// <paramref name="contextSnippet"/> (plus lineBefore/lineAfter) selects one.
    /// </summary>
    public async Task<DocumentEditResult> ConvertMethodToPropertyAsync(FilePathWrapper filePath, string methodName, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        MethodDeclarationSyntax? methodNode = null;
        if (root != null)
        {
            var sourceText = await document.GetTextAsync(cancellationToken);
            var candidates = SyntaxTargetResolver.ResolveCandidates(root, sourceText, methodName, cancellationToken)
                .Where(c => c.Node is MethodDeclarationSyntax)
                .ToList();
            methodNode = SyntaxTargetResolver.ResolveBySnippetOrThrow(candidates, sourceText, contextSnippet, lineBefore, lineAfter,
                (all, matches, failureMode) => SyntaxTargetResolver.BuildHintForCandidates(all, matches, failureMode), filePath: filePath.ToString())?.Node as MethodDeclarationSyntax;
        }

        if (methodNode == null)
        {
            throw MemberRefactoringNotFound.Method(methodName, root, filePath.ToString());
        }

        if (methodNode.ParameterList.Parameters.Any())
        {
            throw new TargetIneligibleException($"Could not convert method to property: methods with parameters cannot become properties. Call {ToolCallHint.Call("GetMethodSource", ("filePath", filePath.ToString()), ("methodName", methodName))} to see its parameters; remove them first or keep it a method.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        if (semanticModel?.GetDeclaredSymbol(methodNode, cancellationToken) is not IMethodSymbol symbol)
        {
            throw CannotConvertToProperty($"'{methodName}' has no method symbol.");
        }

        RequirePropertyShape(methodNode, symbol);
        await RequireNoDependentDeclarationsAsync(symbol, solution, cancellationToken);

        // Same single-pass shape as SignatureEditEngine.RemoveMethodParameterAsync: all edits of a file are collected
        // against one root and applied by one ReplaceNodes, so no edit shifts another's span.
        FilePathWrapper declPath = document.FilePath ?? filePath;
        var rootByPath = new Dictionary<FilePathWrapper, SyntaxNode> { [declPath] = root! };
        var documentByPath = new Dictionary<FilePathWrapper, Document> { [declPath] = document };
        var editNodesByPath = new Dictionary<FilePathWrapper, HashSet<SyntaxNode>> { [declPath] = [methodNode] };
        var callSites = 0;

        var references = await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var refDoc = location.Document;
            var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
            var site = $"{refDoc.FilePath}:{line}";
            if (location.IsImplicit)
            {
                throw CannotConvertToProperty($"'{methodName}' is called implicitly (a pattern-based use such as foreach or await) at {site}.");
            }

            if (refDoc is SourceGeneratedDocument || refDoc.FilePath == null)
            {
                throw CannotConvertToProperty($"'{methodName}' is used in generated code ({refDoc.Name}), which cannot be edited.");
            }

            FilePathWrapper refPath = refDoc.FilePath;
            if (!rootByPath.TryGetValue(refPath, out var refRoot))
            {
                refRoot = await refDoc.GetSyntaxRootAsync(cancellationToken) ?? throw CannotConvertToProperty($"no syntax tree for {refDoc.FilePath}.");
                rootByPath[refPath] = refRoot;
                documentByPath[refPath] = refDoc;
                editNodesByPath[refPath] = [];
            }

            var node = refRoot.FindNode(location.Location.SourceSpan, findInsideTrivia: true, getInnermostNodeForTie: true);
            if (node is not SimpleNameSyntax name)
            {
                throw CannotConvertToProperty($"the use at {site} is not a simple name and cannot be rewritten.");
            }

            if (name.IsPartOfStructuredTrivia())
            {
                if (name.FirstAncestorOrSelf<NameMemberCrefSyntax>() is { Parameters: not null } cref)
                {
                    editNodesByPath[refPath].Add(cref);
                }

                continue;
            }

            if (name.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" }))
            {
                continue;
            }

            ExpressionSyntax callee = name.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Name == name => access,
                MemberBindingExpressionSyntax binding when binding.Name == name => binding,
                _ => name
            };
            if (callee.Parent is not InvocationExpressionSyntax invocation || invocation.Expression != callee || invocation.ArgumentList.Arguments.Count != 0)
            {
                throw CannotConvertToProperty($"'{methodName}' is used as a method group (delegate conversion) at {site}; a property cannot be used that way.");
            }

            var model = await documentByPath[refPath].GetSemanticModelAsync(cancellationToken);
            if (IsResultDiscarded(invocation, model!, cancellationToken))
            {
                throw CannotConvertToProperty($"the result of '{methodName}()' is discarded at {site}; a property access cannot stand as a statement. Options: assign or use the result there, or keep it a method.");
            }

            if (editNodesByPath[refPath].Add(invocation))
            {
                callSites++;
            }
        }

        var result = new DocumentChangeSet();
        foreach (var (path, nodes) in editNodesByPath)
        {
            if (nodes.Count == 0)
            {
                continue;
            }

            var fileDocument = documentByPath[path];
            var newRoot = rootByPath[path].ReplaceNodes(nodes, (original, rewritten) => rewritten switch
            {
                MethodDeclarationSyntax m => ToExpressionProperty(m),
                InvocationExpressionSyntax i => i.Expression.WithLeadingTrivia(i.GetLeadingTrivia()).WithTrailingTrivia(i.GetTrailingTrivia()),
                NameMemberCrefSyntax c => c.WithParameters(null),
                _ => rewritten
            });
            var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(fileDocument, newRoot, await _workspaceManager.ResolveEolAsync(fileDocument, cancellationToken), cancellationToken);
            result[path.Equals(declPath) ? filePath : path] = (await formatted.GetTextAsync(cancellationToken)).ToString();
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = result[filePath],
            Changes = result,
            Message = $"Converted '{methodName}' to a property; {callSites} call site(s) rewritten, {result.Count} file(s) changed. Nothing is written yet."
        };
    }

    private static TargetIneligibleException CannotConvertToProperty(string fact) => new($"Could not convert method to property: {fact}");

    // Declaration-only checks: what the method itself must look like to become an expression-bodied property.
    private static void RequirePropertyShape(MethodDeclarationSyntax method, IMethodSymbol symbol)
    {
        var name = symbol.Name;
        if (symbol.IsGenericMethod)
        {
            throw CannotConvertToProperty($"'{name}' has type parameters.");
        }

        if (symbol.ReturnsVoid)
        {
            throw CannotConvertToProperty($"'{name}' returns void.");
        }

        if (symbol.IsAsync)
        {
            throw CannotConvertToProperty($"'{name}' is async; a property accessor cannot be async.");
        }

        if (symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract || symbol.ContainingType.TypeKind == TypeKind.Interface || method.ExplicitInterfaceSpecifier != null)
        {
            throw CannotConvertToProperty($"'{name}' is virtual, abstract, an override or an interface member; related declarations would no longer match.");
        }

        if (method.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword) || m.IsKind(SyntaxKind.ExternKeyword)))
        {
            throw CannotConvertToProperty($"'{name}' is partial or extern.");
        }

        if (method.AttributeLists.Any(a => a.Target != null) || symbol.GetAttributes().Any(a => !AllowsProperty(a.AttributeClass)))
        {
            throw CannotConvertToProperty($"'{name}' has an attribute that is not valid on a property.");
        }

        if (method.ExpressionBody != null)
        {
            return;
        }

        if (method.Body?.Statements is not [ReturnStatementSyntax { Expression: { } returned }])
        {
            throw CannotConvertToProperty("the method body must be a single return statement or an expression body.");
        }

        if (method.Body.DescendantTrivia().Any(t => (t.IsDirective || t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)) && !returned.Span.Contains(t.Span)))
        {
            throw CannotConvertToProperty($"the body of '{name}' has comments or directives outside the returned expression, which would be lost. Options: move them above the method first.");
        }
    }

    private static bool AllowsProperty(INamedTypeSymbol? attributeClass)
    {
        for (var type = attributeClass; type != null; type = type.BaseType)
        {
            var usage = type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute");
            if (usage?.ConstructorArguments is [{ Value: int validOn }])
            {
                return ((AttributeTargets)validOn & AttributeTargets.Property) != 0;
            }
        }

        return true;
    }

    // Other declarations that would break or change meaning: overloads, same-named inherited or derived members, and
    // interface members this method implements (also on behalf of a derived class).
    private static async Task RequireNoDependentDeclarationsAsync(IMethodSymbol symbol, Solution solution, CancellationToken cancellationToken)
    {
        var name = symbol.Name;
        var containingType = symbol.ContainingType;
        if (containingType.GetMembers(name).Length > 1)
        {
            throw CannotConvertToProperty($"'{containingType.Name}' declares more than one member named '{name}' (overloads).");
        }

        for (var baseType = containingType.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (baseType.GetMembers(name).Length > 0)
            {
                throw CannotConvertToProperty($"base type '{baseType.Name}' also declares a member named '{name}'.");
            }
        }

        var types = new List<INamedTypeSymbol> { containingType };
        if (containingType.TypeKind == TypeKind.Class)
        {
            var derived = (await SymbolFinder.FindDerivedClassesAsync(containingType, solution, cancellationToken: cancellationToken)).ToList();
            var clash = derived.AnyOneOrDefault(t => t.GetMembers(name).Length > 0);
            if (clash != null)
            {
                throw CannotConvertToProperty($"derived type '{clash.Name}' declares a member named '{name}'.");
            }

            types.AddRange(derived);
        }

        var methodId = symbol.OriginalDefinition.GetDocumentationCommentId();
        foreach (var type in types)
        {
            var implemented = type.AllInterfaces.SelectMany(i => i.GetMembers(name))
                .AnyOneOrDefault(m => type.FindImplementationForInterfaceMember(m)?.OriginalDefinition.GetDocumentationCommentId() == methodId);
            if (implemented != null)
            {
                throw CannotConvertToProperty($"'{name}' implements '{implemented.ContainingType.Name}.{name}'.");
            }
        }
    }

    // A property access is not a valid statement, so M() whose value nobody reads cannot become M.
    private static bool IsResultDiscarded(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken cancellationToken)
    {
        SyntaxNode current = invocation;
        while (current.Parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == current)
        {
            current = conditional;
        }

        static bool IsVoidLike(ISymbol? symbol) => symbol is IMethodSymbol method
            && (method.ReturnsVoid || (method.IsAsync && method.ReturnType is INamedTypeSymbol { Arity: 0, Name: "Task" or "ValueTask" }));

        return current.Parent switch
        {
            ExpressionStatementSyntax => true,
            ForStatementSyntax loop => loop.Incrementors.Any(e => e == current) || loop.Initializers.Any(e => e == current),
            LambdaExpressionSyntax lambda => IsVoidLike(model.GetSymbolInfo(lambda, cancellationToken).Symbol),
            ArrowExpressionClauseSyntax arrow => IsVoidLike(model.GetDeclaredSymbol(arrow.Parent!, cancellationToken)),
            _ => false
        };
    }

    private static PropertyDeclarationSyntax ToExpressionProperty(MethodDeclarationSyntax method)
    {
        var arrow = method.ExpressionBody
            ?? SyntaxFactory.ArrowExpressionClause(((ReturnStatementSyntax)method.Body!.Statements[0]).Expression!.WithoutTrivia());
        return SyntaxFactory.PropertyDeclaration(method.AttributeLists, method.Modifiers, method.ReturnType, null, method.Identifier, null, arrow, null, SyntaxFactory.Token(SyntaxKind.SemicolonToken))
            .WithLeadingTrivia(method.GetLeadingTrivia())
            .WithTrailingTrivia(method.GetTrailingTrivia())
            .WithAdditionalAnnotations(Formatter.Annotation);
    }
}
