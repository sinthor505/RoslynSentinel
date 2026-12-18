using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("PersistentWorkspaceManagerApiSnapshot")]
public class PersistentWorkspaceManagerApiSnapshotTests
{
    private const int ExpectedInterfaceCount = 20;

    private const BindingFlags DeclaredPublic =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private sealed record Entry(string Kind, string Name, string ReturnType, string ParameterTypes);

    private sealed record MapEntry(string Interface, string Member, string ParameterTypes, string TargetName);

    private static readonly Entry[] ExpectedSurface =
    [
        new("Constructor", ".ctor", "System.Void", "Microsoft.Extensions.Logging.ILogger<RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager>, RoslynSentinel.Common.OperationLedger.IScopedOperationLedger, RoslynSentinel.Common.ActiveToolSurface, RoslynSentinel.Common.RepoQuery.IRepoProbe, RoslynSentinel.Common.Configuration.SentinelConfiguration, RoslynSentinel.Common.WorkspaceManagement.IWorkspaceWarmup"),
        new("Method", "ApplyProposedChangesAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.EditApplication.ApplyChangesResult>", "System.Collections.Generic.Dictionary<RoslynSentinel.Common.Paths.FilePathWrapper, System.String>, System.Int32, System.Boolean, System.Boolean, System.IProgress<RoslynSentinel.Common.Data.EngineProgress>, System.Threading.CancellationToken, System.Collections.Generic.IReadOnlyCollection<RoslynSentinel.Common.Paths.FilePathWrapper>, System.Boolean, System.String, RoslynSentinel.Common.WorkspaceManagement.StaleReadPolicy, System.Boolean"),
        new("Method", "CheckBreaker", "RoslynSentinel.Common.Migration.BatchResultSummary", ""),
        new("Method", "CheckRateLimit", "System.String", "System.String, System.Int32"),
        new("Method", "ClearExternalFileChanges", "System.Void", ""),
        new("Method", "ClearExternalFileChanges", "System.Void", "System.Collections.Generic.IReadOnlyCollection<System.String>"),
        new("Method", "ClearSessionHalt", "System.Void", ""),
        new("Method", "Dispose", "System.Void", ""),
        new("Method", "FlushPendingFoldsAsync", "System.Threading.Tasks.Task", "System.Threading.CancellationToken"),
        new("Method", "ForceRelease", "System.Int32", ""),
        new("Method", "GetBreakerDirective", "System.String", ""),
        new("Method", "GetBreakerSeverity", "System.String", ""),
        new("Method", "GetBreakerStatus", "RoslynSentinel.Common.CallGuards.BreakerStatusReport", ""),
        new("Method", "GetContentExternalFileChangesAsync", "System.Threading.Tasks.Task<System.Collections.Generic.List<System.String>>", "System.Threading.CancellationToken"),
        new("Method", "GetCurrentSolutionAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.Solution>", "System.Threading.CancellationToken"),
        new("Method", "GetDiagnostics", "System.Collections.Generic.IEnumerable<System.String>", ""),
        new("Method", "GetDocumentAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.Lookup.DocumentLookupResult>", "RoslynSentinel.Common.Paths.FilePathWrapper, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetDocumentTextAsync", "System.Threading.Tasks.Task<System.String>", "RoslynSentinel.Common.Paths.FilePathWrapper, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetDocumentsAsync", "System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Microsoft.CodeAnalysis.Document>>", "RoslynSentinel.Common.Lookup.DocumentScope, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetExternalFileChanges", "System.Collections.Generic.List<System.String>", ""),
        new("Method", "GetHealthComponents", "RoslynSentinel.Common.WorkspaceManagement.HealthComponents", ""),
        new("Method", "GetOpenEntries", "System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.OperationLedger.LedgerEntryBase>", ""),
        new("Method", "GetSolutionAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.Solution>", "RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetSolutionFolderItems", "System.Collections.Generic.List<RoslynSentinel.Common.Data.SolutionFolderItem>", ""),
        new("Method", "GetSolutionRoot", "System.String", ""),
        new("Method", "GetWorkspaceLoadErrors", "System.Collections.Generic.List<System.String>", ""),
        new("Method", "GetWorkspaceStatus", "RoslynSentinel.Common.WorkspaceManagement.WorkspaceStatus", ""),
        new("Method", "IsBlocked", "System.Boolean", "RoslynSentinel.Common.Paths.FilePathWrapper, System.String&"),
        new("Method", "IsSessionHalted", "System.Boolean", ""),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.TimeSpan, RoslynSentinel.Common.WorkspaceManagement.WorkspaceReloadTriggerKind, System.Threading.Tasks.Task, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.TimeSpan, RoslynSentinel.Common.WorkspaceManagement.WorkspaceReloadTriggerKind, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.TimeSpan, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.Threading.CancellationToken"),
        new("Method", "RecordBatchOutcome", "System.Void", "System.Int32, System.Int32, System.Int32, System.Int32"),
        new("Method", "RecordFix", "System.Void", "System.Collections.Generic.IReadOnlyList<System.String>, System.String"),
        new("Method", "RecordObserved", "System.Void", "RoslynSentinel.Common.Paths.FilePathWrapper, System.String"),
        new("Method", "RecordSearchOutcome", "System.Boolean", "System.Int32"),
        new("Method", "RecordUndo", "System.Void", "System.String"),
        new("Method", "RegisterOwnWrites", "System.Void", "System.Collections.Generic.IReadOnlyCollection<System.String>"),
        new("Method", "RemoveDocumentByPathAsync", "System.Threading.Tasks.Task", "RoslynSentinel.Common.Paths.FilePathWrapper, System.Threading.CancellationToken"),
        new("Method", "ResolveByDocCommentIdAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.ISymbol>", "System.String, System.String, System.Threading.CancellationToken"),
        new("Method", "ResolveEol", "System.String", "System.String, System.String"),
        new("Method", "ResolveFromWire", "RoslynSentinel.Common.Paths.FilePathWrapper", "System.String"),
        new("Method", "ResolveFromWireAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.Lookup.SymbolResolution>", "System.String, System.String, System.Threading.CancellationToken, System.Func<System.String, System.String>"),
        new("Method", "ResolveSymbolAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.ISymbol>", "RoslynSentinel.Common.Lookup.SymbolHandle, System.Threading.CancellationToken"),
        new("Method", "RetryFailedChangesAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.EditApplication.ApplyChangesResult>", "System.Collections.Generic.List<System.String>, System.Int32, System.Threading.CancellationToken"),
        new("Method", "SetTestEditAttributionLedger", "System.Void", "RoslynSentinel.Common.OperationLedger.EditAttributionLedger"),
        new("Method", "SetTestSolution", "System.Void", "Microsoft.CodeAnalysis.Solution"),
        new("Method", "SyncFileFromDiskIfStaleAsync", "System.Threading.Tasks.Task", "RoslynSentinel.Common.Paths.FilePathWrapper, System.Threading.CancellationToken"),
        new("Method", "TrackSymbol", "System.Void", "System.String, RoslynSentinel.Common.Lookup.SymbolHandle"),
        new("Method", "TryOpen", "System.Boolean", "System.String, System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.OperationLedger.LedgerEntryBase>, System.String&, System.String"),
        new("Method", "TryRelease", "System.Boolean", ""),
        new("Method", "WaitForLoadAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.WorkspaceManagement.SolutionLoadStatus>", "System.TimeSpan, System.Threading.CancellationToken"),
        new("Property", "BackgroundReloadInProgress", "System.Boolean", ""),
        new("Property", "BaseRepoDirectory", "System.String", ""),
        new("Property", "Breakers", "RoslynSentinel.Common.CallGuards.WorkspaceBreakers", ""),
        new("Property", "CurrentSolution", "Microsoft.CodeAnalysis.Solution", ""),
        new("Property", "DefaultLoadTimeout", "System.TimeSpan", ""),
new("Property", "EditAttributions", "RoslynSentinel.Common.OperationLedger.EditAttributionLedger", ""),
new("Property", "EditEffects", "RoslynSentinel.Common.OperationLedger.EditEffectIndex", ""),
        new("Property", "EolModeOverride", "System.Nullable<RoslynSentinel.Common.LineEndings.EolMode>", ""),
        new("Property", "Lease", "RoslynSentinel.Common.WorkspaceManagement.EdgeGateLease", ""),
        new("Property", "LoadState", "RoslynSentinel.Common.WorkspaceManagement.SolutionLoadState", ""),
        new("Property", "ObservedContent", "RoslynSentinel.Common.OperationLedger.IObservedContentLedger", ""),
        new("Property", "OpenOperationName", "System.String", ""),
        new("Property", "OpeningChangeId", "System.String", ""),
        new("Property", "ProjectCount", "System.Int32", ""),
        new("Property", "RateLimiter", "RoslynSentinel.Common.CallGuards.IRateLimiter", ""),
        new("Property", "ReloadFailure", "RoslynSentinel.Common.WorkspaceManagement.WorkspaceReloadFailure", ""),
        new("Property", "SolutionLoadStatus", "RoslynSentinel.Common.WorkspaceManagement.SolutionLoadStatus", ""),
        new("Property", "SolutionPath", "System.String", ""),
        new("Property", "WorkspaceVersion", "System.Int32", ""),
    ];

    private static readonly MapEntry[] ExpectedInterfaceMaps =
    [
        new("RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker", "RecordSearchOutcome", "System.Int32", "RecordSearchOutcome"),
        new("RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker", "Reset", "", "RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker.Reset"),
        new("RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker", "StateMessage", "System.Func<System.String, System.Boolean>", "RoslynSentinel.Common.CallGuards.IAutomaticCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.WorkspaceManagement.IBackgroundReloadSource", "get_BackgroundReloadInProgress", "", "get_BackgroundReloadInProgress"),
        new("RoslynSentinel.Common.CallGuards.ICircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.CallGuards.ICircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.CallGuards.ICircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.CallGuards.ICircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.WorkspaceManagement.IEdgeGateLeaseSource", "get_Lease", "", "get_Lease"),
new("RoslynSentinel.Common.OperationLedger.IEditAttributionLedgerProvider", "get_EditAttributions", "", "get_EditAttributions"),
new("RoslynSentinel.Common.OperationLedger.IEditEffectIndexProvider", "get_EditEffects", "", "get_EditEffects"),
        new("RoslynSentinel.Common.LineEndings.IEolResolver", "ResolveEol", "System.String, System.String", "ResolveEol"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "CheckBreaker", "", "CheckBreaker"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "GetBreakerDirective", "", "GetBreakerDirective"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "GetBreakerSeverity", "", "GetBreakerSeverity"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "GetBreakerStatus", "", "GetBreakerStatus"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.CallGuards.IManualCircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "RecordBatchOutcome", "System.Int32, System.Int32, System.Int32, System.Int32", "RecordBatchOutcome"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "Reset", "", "RoslynSentinel.Common.CallGuards.IManualCircuitBreaker.Reset"),
        new("RoslynSentinel.Common.CallGuards.IManualCircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.CallGuards.IManualCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.OperationLedger.IObservedContentLedger", "RecordObserved", "RoslynSentinel.Common.Paths.FilePathWrapper, System.String", "RecordObserved"),
        new("RoslynSentinel.Common.CallGuards.IRateLimiter", "CheckRateLimit", "System.String, System.Int32", "CheckRateLimit"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "ForceRelease", "", "ForceRelease"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "GetOpenEntries", "", "GetOpenEntries"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "IsBlocked", "RoslynSentinel.Common.Paths.FilePathWrapper, System.String&", "IsBlocked"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "RecordFix", "System.Collections.Generic.IReadOnlyList<System.String>, System.String", "RecordFix"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "RecordUndo", "System.String", "RecordUndo"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "TryOpen", "System.String, System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.OperationLedger.LedgerEntryBase>, System.String&, System.String", "TryOpen"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "TryRelease", "", "TryRelease"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "get_OpenOperationName", "", "get_OpenOperationName"),
new("RoslynSentinel.Common.OperationLedger.IScopedOperationLedger", "get_OpeningChangeId", "", "get_OpeningChangeId"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "GetCurrentSolutionAsync", "System.Threading.CancellationToken", "GetCurrentSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "GetSolutionFolderItems", "", "GetSolutionFolderItems"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "GetSolutionRoot", "", "GetSolutionRoot"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "ResolveFromWire", "System.String", "ResolveFromWire"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "WaitForLoadAsync", "System.TimeSpan, System.Threading.CancellationToken", "WaitForLoadAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_BaseRepoDirectory", "", "get_BaseRepoDirectory"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_LoadState", "", "get_LoadState"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_ProjectCount", "", "get_ProjectCount"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_SolutionLoadStatus", "", "get_SolutionLoadStatus"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_SolutionPath", "", "get_SolutionPath"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "get_WorkspaceVersion", "", "get_WorkspaceVersion"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "set_BaseRepoDirectory", "System.String", "set_BaseRepoDirectory"),
        new("RoslynSentinel.Common.WorkspaceManagement.ISolutionProvider", "set_SolutionPath", "System.String", "set_SolutionPath"),
        new("RoslynSentinel.Common.Lookup.ISymbolResolver", "ResolveFromWireAsync", "System.String, System.String, System.Threading.CancellationToken, System.Func<System.String, System.String>", "ResolveFromWireAsync"),
        new("RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker", "IsTripped", "", "RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker.IsTripped"),
        new("RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker", "StateMessage", "", "RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker.StateMessage"),
        new("RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker", "Trip", "System.String, System.String, System.String", "RoslynSentinel.Common.CallGuards.IUnrecoverableBreaker.Trip"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "ClearExternalFileChanges", "", "ClearExternalFileChanges"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "ClearExternalFileChanges", "System.Collections.Generic.IReadOnlyCollection<System.String>", "ClearExternalFileChanges"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "ClearSessionHalt", "", "ClearSessionHalt"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetContentExternalFileChangesAsync", "System.Threading.CancellationToken", "GetContentExternalFileChangesAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetDiagnostics", "", "GetDiagnostics"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetExternalFileChanges", "", "GetExternalFileChanges"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetHealthComponents", "", "GetHealthComponents"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetWorkspaceLoadErrors", "", "GetWorkspaceLoadErrors"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "GetWorkspaceStatus", "", "GetWorkspaceStatus"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "IsSessionHalted", "", "IsSessionHalted"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceHealthReporter", "RegisterOwnWrites", "System.Collections.Generic.IReadOnlyCollection<System.String>", "RegisterOwnWrites"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "Dispose", "", "Dispose"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "ResolveByDocCommentIdAsync", "System.String, System.String, System.Threading.CancellationToken", "ResolveByDocCommentIdAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "ResolveSymbolAsync", "RoslynSentinel.Common.Lookup.SymbolHandle, System.Threading.CancellationToken", "ResolveSymbolAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "SetTestSolution", "Microsoft.CodeAnalysis.Solution", "SetTestSolution"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "TrackSymbol", "System.String, RoslynSentinel.Common.Lookup.SymbolHandle", "TrackSymbol"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "get_Breakers", "", "get_Breakers"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "get_ObservedContent", "", "get_ObservedContent"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceManager", "get_RateLimiter", "", "get_RateLimiter"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "ApplyProposedChangesAsync", "System.Collections.Generic.Dictionary<RoslynSentinel.Common.Paths.FilePathWrapper, System.String>, System.Int32, System.Boolean, System.Boolean, System.IProgress<RoslynSentinel.Common.Data.EngineProgress>, System.Threading.CancellationToken, System.Collections.Generic.IReadOnlyCollection<RoslynSentinel.Common.Paths.FilePathWrapper>, System.Boolean, System.String, RoslynSentinel.Common.WorkspaceManagement.StaleReadPolicy, System.Boolean", "ApplyProposedChangesAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "FlushPendingFoldsAsync", "System.Threading.CancellationToken", "FlushPendingFoldsAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.String, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.String, System.TimeSpan, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "RemoveDocumentByPathAsync", "RoslynSentinel.Common.Paths.FilePathWrapper, System.Threading.CancellationToken", "RemoveDocumentByPathAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "RetryFailedChangesAsync", "System.Collections.Generic.List<System.String>, System.Int32, System.Threading.CancellationToken", "RetryFailedChangesAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceMutator", "SyncFileFromDiskIfStaleAsync", "RoslynSentinel.Common.Paths.FilePathWrapper, System.Threading.CancellationToken", "SyncFileFromDiskIfStaleAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReader", "GetDocumentAsync", "RoslynSentinel.Common.Paths.FilePathWrapper, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken", "GetDocumentAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReader", "GetDocumentTextAsync", "RoslynSentinel.Common.Paths.FilePathWrapper, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken", "GetDocumentTextAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReader", "GetDocumentsAsync", "RoslynSentinel.Common.Lookup.DocumentScope, RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken", "GetDocumentsAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReader", "GetSolutionAsync", "RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken", "GetSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReader", "TryGetSolutionAsync", "RoslynSentinel.Common.WorkspaceManagement.ReadSource, System.Threading.CancellationToken", "TryGetSolutionAsync"),
        new("RoslynSentinel.Common.WorkspaceManagement.IWorkspaceReloadFailureProvider", "get_ReloadFailure", "", "get_ReloadFailure"),
        new("System.IDisposable", "Dispose", "", "Dispose"),
    ];

    [Test]
    public void PublicSurface_MatchesBaseline()
    {
        Entry[] actual = ReadSurface(typeof(PersistentWorkspaceManager));
        Assert.That(actual, Is.EquivalentTo(ExpectedSurface));
    }

    [Test]
    public void InterfaceMaps_MatchBaseline()
    {
        Type manager = typeof(PersistentWorkspaceManager);
        Assert.That(manager.GetInterfaces(), Has.Length.EqualTo(ExpectedInterfaceCount));
        Assert.That(CollectInterfaceMaps(manager), Is.EquivalentTo(ExpectedInterfaceMaps));
    }

    private static Entry[] ReadSurface(Type type)
    {
        var entries = new List<Entry>();
        foreach (ConstructorInfo ctor in type.GetConstructors(DeclaredPublic))
        {
            entries.Add(new Entry("Constructor", ".ctor", "System.Void", ParameterTypes(ctor.GetParameters())));
        }

        foreach (MethodInfo method in type.GetMethods(DeclaredPublic))
        {
            if (method.IsSpecialName)
            {
                continue;
            }

            entries.Add(new Entry("Method", method.Name, TypeName(method.ReturnType), ParameterTypes(method.GetParameters())));
        }

        foreach (PropertyInfo property in type.GetProperties(DeclaredPublic))
        {
            entries.Add(new Entry("Property", property.Name, TypeName(property.PropertyType), ParameterTypes(property.GetIndexParameters())));
        }

        foreach (FieldInfo field in type.GetFields(DeclaredPublic))
        {
            entries.Add(new Entry("Field", field.Name, TypeName(field.FieldType), string.Empty));
        }

        foreach (EventInfo evt in type.GetEvents(DeclaredPublic))
        {
            string handler = evt.EventHandlerType is { } handlerType ? TypeName(handlerType) : string.Empty;
            entries.Add(new Entry("Event", evt.Name, handler, string.Empty));
        }

        return entries.ToArray();
    }

    private static List<MapEntry> CollectInterfaceMaps(Type manager)
    {
        var maps = new List<MapEntry>();
        foreach (Type iface in manager.GetInterfaces())
        {
            InterfaceMapping map = manager.GetInterfaceMap(iface);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                MethodInfo target = map.TargetMethods[i];
                // A default interface method the manager does not override reports the interface method as its target.
                bool defaultImplementation = target.DeclaringType == iface && !map.InterfaceMethods[i].IsAbstract;
                if (!defaultImplementation)
                {
                    Assert.That(target.DeclaringType, Is.EqualTo(manager));
                }
                maps.Add(new MapEntry(
                    TypeName(iface),
                    map.InterfaceMethods[i].Name,
                    ParameterTypes(map.InterfaceMethods[i].GetParameters()),
                    target.Name));
            }
        }

        return maps;
    }

    private static string ParameterTypes(ParameterInfo[] parameters) =>
        string.Join(", ", parameters.Select(p => TypeName(p.ParameterType)));

    private static string TypeName(Type type)
    {
        if (type.IsByRef)
        {
            return TypeName(type.GetElementType()!) + "&";
        }

        if (type.IsArray)
        {
            return TypeName(type.GetElementType()!) + "[]";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            string name = Regex.Replace(definition.FullName ?? definition.Name, @"`\d+", string.Empty);
            return name + "<" + string.Join(", ", type.GetGenericArguments().Select(TypeName)) + ">";
        }

        return type.FullName ?? type.Name;
    }
}
