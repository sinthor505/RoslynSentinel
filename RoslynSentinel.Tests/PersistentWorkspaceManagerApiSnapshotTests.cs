using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using RoslynSentinel.Common;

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
        new("Constructor", ".ctor", "System.Void", "Microsoft.Extensions.Logging.ILogger<RoslynSentinel.Common.IWorkspaceManager>, RoslynSentinel.Common.IScopedOperationLedger, RoslynSentinel.Common.ActiveToolSurface, RoslynSentinel.Common.IRepoProbe, RoslynSentinel.Common.SentinelConfiguration, RoslynSentinel.Common.IWorkspaceWarmup"),
        new("Method", "ApplyProposedChangesAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.ApplyChangesResult>", "System.Collections.Generic.Dictionary<RoslynSentinel.Common.FilePathWrapper, System.String>, System.Int32, System.Boolean, System.Boolean, System.IProgress<RoslynSentinel.Common.EngineProgress>, System.Threading.CancellationToken, System.Collections.Generic.IReadOnlyCollection<RoslynSentinel.Common.FilePathWrapper>, System.Boolean, System.String, RoslynSentinel.Common.StaleReadPolicy, System.Boolean"),
        new("Method", "CachePendingChangeset", "System.String", "RoslynSentinel.Common.DocumentChangeSet, System.Int32, System.Boolean"),
        new("Method", "CheckBreaker", "RoslynSentinel.Common.BatchResultSummary", ""),
        new("Method", "CheckRateLimit", "System.String", "System.String, System.Int32"),
        new("Method", "ClearExternalFileChanges", "System.Void", ""),
        new("Method", "ClearExternalFileChanges", "System.Void", "System.Collections.Generic.IReadOnlyCollection<System.String>"),
        new("Method", "ClearSessionHalt", "System.Void", ""),
        new("Method", "Dispose", "System.Void", ""),
        new("Method", "FlushPendingFoldsAsync", "System.Threading.Tasks.Task", "System.Threading.CancellationToken"),
        new("Method", "ForceRelease", "System.Int32", ""),
        new("Method", "GetBreakerDirective", "System.String", ""),
        new("Method", "GetBreakerSeverity", "System.String", ""),
        new("Method", "GetBreakerStatus", "RoslynSentinel.Common.BreakerStatusReport", ""),
        new("Method", "GetCompilationAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.Compilation>", "Microsoft.CodeAnalysis.ProjectId, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetContentExternalFileChangesAsync", "System.Threading.Tasks.Task<System.Collections.Generic.List<System.String>>", "System.Threading.CancellationToken"),
        new("Method", "GetCurrentSolutionAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.Solution>", "System.Threading.CancellationToken"),
        new("Method", "GetDiagnostics", "System.Collections.Generic.IEnumerable<System.String>", ""),
        new("Method", "GetDocumentAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.DocumentLookupResult>", "RoslynSentinel.Common.FilePathWrapper, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetDocumentTextAsync", "System.Threading.Tasks.Task<System.String>", "RoslynSentinel.Common.FilePathWrapper, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetDocumentsAsync", "System.Threading.Tasks.Task<System.Collections.Generic.IReadOnlyList<Microsoft.CodeAnalysis.Document>>", "RoslynSentinel.Common.DocumentScope, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetExternalFileChanges", "System.Collections.Generic.List<System.String>", ""),
        new("Method", "GetHealthComponents", "RoslynSentinel.Common.HealthComponents", ""),
        new("Method", "GetOpenEntries", "System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.LedgerEntryBase>", ""),
        new("Method", "GetSolutionAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.Solution>", "RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken"),
        new("Method", "GetSolutionFolderItems", "System.Collections.Generic.List<System.ValueTuple<System.String, System.String>>", ""),
        new("Method", "GetSolutionRoot", "System.String", ""),
        new("Method", "GetWorkspaceLoadErrors", "System.Collections.Generic.List<System.String>", ""),
        new("Method", "GetWorkspaceStatus", "RoslynSentinel.Common.WorkspaceStatus", ""),
        new("Method", "IsBlocked", "System.Boolean", "RoslynSentinel.Common.FilePathWrapper, System.String&"),
        new("Method", "IsSessionHalted", "System.Boolean", ""),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.TimeSpan, RoslynSentinel.Common.WorkspaceReloadTriggerKind, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.String, System.TimeSpan, System.Threading.CancellationToken"),
        new("Method", "LoadSolutionAsync", "System.Threading.Tasks.Task", "System.String, System.Threading.CancellationToken"),
        new("Method", "RecordBatchOutcome", "System.Void", "System.Int32, System.Int32, System.Int32, System.Int32"),
        new("Method", "RecordFix", "System.Void", "System.Collections.Generic.IReadOnlyList<System.String>, System.String"),
        new("Method", "RecordObserved", "System.Void", "RoslynSentinel.Common.FilePathWrapper, System.String"),
        new("Method", "RecordSearchOutcome", "System.Boolean", "System.Int32"),
        new("Method", "RecordUndo", "System.Void", "System.String"),
        new("Method", "RegisterOwnWrites", "System.Void", "System.Collections.Generic.IReadOnlyCollection<System.String>"),
        new("Method", "RemoveDocumentByPathAsync", "System.Threading.Tasks.Task", "RoslynSentinel.Common.FilePathWrapper, System.Threading.CancellationToken"),
        new("Method", "ResolveByDocCommentIdAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.ISymbol>", "System.String, System.String, System.Threading.CancellationToken"),
        new("Method", "ResolveEol", "System.String", "System.String, System.String"),
        new("Method", "ResolveFromWire", "RoslynSentinel.Common.FilePathWrapper", "System.String"),
        new("Method", "ResolveFromWireAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.SymbolResolution>", "System.String, System.String, System.Threading.CancellationToken, System.Func<System.String, System.String>"),
        new("Method", "ResolveSymbolAsync", "System.Threading.Tasks.Task<Microsoft.CodeAnalysis.ISymbol>", "RoslynSentinel.Common.SymbolHandle, System.Threading.CancellationToken"),
        new("Method", "RetryFailedChangesAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.ApplyChangesResult>", "System.Collections.Generic.List<System.String>, System.Int32, System.Threading.CancellationToken"),
        new("Method", "SetTestEditAttributionLedger", "System.Void", "RoslynSentinel.Common.EditAttributionLedger"),
        new("Method", "SetTestSolution", "System.Void", "Microsoft.CodeAnalysis.Solution"),
        new("Method", "SyncFileFromDiskIfStaleAsync", "System.Threading.Tasks.Task", "RoslynSentinel.Common.FilePathWrapper, System.Threading.CancellationToken"),
        new("Method", "TakePendingChangeset", "System.Nullable<System.ValueTuple<RoslynSentinel.Common.DocumentChangeSet, System.Int32, System.Boolean>>", "System.String"),
        new("Method", "TrackSymbol", "System.Void", "System.String, RoslynSentinel.Common.SymbolHandle"),
        new("Method", "TryOpen", "System.Boolean", "System.String, System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.LedgerEntryBase>, System.String&, System.String"),
        new("Method", "TryRelease", "System.Boolean", ""),
        new("Method", "WaitForLoadAsync", "System.Threading.Tasks.Task<RoslynSentinel.Common.SolutionLoadStatus>", "System.TimeSpan, System.Threading.CancellationToken"),
        new("Property", "BackgroundReloadInProgress", "System.Boolean", ""),
        new("Property", "BaseRepoDirectory", "System.String", ""),
        new("Property", "CurrentSolution", "Microsoft.CodeAnalysis.Solution", ""),
        new("Property", "DefaultLoadTimeout", "System.TimeSpan", ""),
        new("Property", "EditAttributions", "RoslynSentinel.Common.EditAttributionLedger", ""),
        new("Property", "EditEffects", "RoslynSentinel.Common.EditEffectIndex", ""),
        new("Property", "EolModeOverride", "System.Nullable<RoslynSentinel.Common.EolMode>", ""),
        new("Property", "Lease", "RoslynSentinel.Common.EdgeGateLease", ""),
        new("Property", "LoadState", "RoslynSentinel.Common.SolutionLoadState", ""),
        new("Property", "OpenOperationName", "System.String", ""),
        new("Property", "OpeningChangeId", "System.String", ""),
        new("Property", "ProjectCount", "System.Int32", ""),
        new("Property", "ReloadFailure", "RoslynSentinel.Common.WorkspaceReloadFailure", ""),
        new("Property", "SolutionLoadStatus", "RoslynSentinel.Common.SolutionLoadStatus", ""),
        new("Property", "SolutionPath", "System.String", ""),
        new("Property", "WorkspaceVersion", "System.Int32", ""),
    ];

    private static readonly MapEntry[] ExpectedInterfaceMaps =
    [
        new("RoslynSentinel.Common.IAutomaticCircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.IAutomaticCircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.IAutomaticCircuitBreaker", "RecordSearchOutcome", "System.Int32", "RecordSearchOutcome"),
        new("RoslynSentinel.Common.IAutomaticCircuitBreaker", "Reset", "", "RoslynSentinel.Common.IAutomaticCircuitBreaker.Reset"),
        new("RoslynSentinel.Common.IAutomaticCircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.IAutomaticCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.IAutomaticCircuitBreaker", "StateMessage", "System.Func<System.String, System.Boolean>", "RoslynSentinel.Common.IAutomaticCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.IBackgroundReloadSource", "get_BackgroundReloadInProgress", "", "get_BackgroundReloadInProgress"),
        new("RoslynSentinel.Common.ICircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.ICircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.ICircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.ICircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.IEdgeGateLeaseSource", "get_Lease", "", "get_Lease"),
        new("RoslynSentinel.Common.IEditAttributionLedgerProvider", "get_EditAttributions", "", "get_EditAttributions"),
        new("RoslynSentinel.Common.IEditEffectIndexProvider", "get_EditEffects", "", "get_EditEffects"),
        new("RoslynSentinel.Common.IEolResolver", "ResolveEol", "System.String, System.String", "ResolveEol"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "CheckBreaker", "", "CheckBreaker"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "GetBreakerDirective", "", "GetBreakerDirective"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "GetBreakerSeverity", "", "GetBreakerSeverity"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "GetBreakerStatus", "", "GetBreakerStatus"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "IsTripped", "", "RoslynSentinel.Common.IManualCircuitBreaker.IsTripped"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "RecordBatchOutcome", "System.Int32, System.Int32, System.Int32, System.Int32", "RecordBatchOutcome"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "Reset", "", "RoslynSentinel.Common.IManualCircuitBreaker.Reset"),
        new("RoslynSentinel.Common.IManualCircuitBreaker", "StateMessage", "", "RoslynSentinel.Common.IManualCircuitBreaker.StateMessage"),
        new("RoslynSentinel.Common.IObservedContentLedger", "RecordObserved", "RoslynSentinel.Common.FilePathWrapper, System.String", "RecordObserved"),
        new("RoslynSentinel.Common.IRateLimiter", "CheckRateLimit", "System.String, System.Int32", "CheckRateLimit"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "ForceRelease", "", "ForceRelease"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "GetOpenEntries", "", "GetOpenEntries"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "IsBlocked", "RoslynSentinel.Common.FilePathWrapper, System.String&", "IsBlocked"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "RecordFix", "System.Collections.Generic.IReadOnlyList<System.String>, System.String", "RecordFix"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "RecordUndo", "System.String", "RecordUndo"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "TryOpen", "System.String, System.Collections.Generic.IReadOnlyList<RoslynSentinel.Common.LedgerEntryBase>, System.String&, System.String", "TryOpen"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "TryRelease", "", "TryRelease"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "get_OpenOperationName", "", "get_OpenOperationName"),
        new("RoslynSentinel.Common.IScopedOperationLedger", "get_OpeningChangeId", "", "get_OpeningChangeId"),
        new("RoslynSentinel.Common.ISolutionProvider", "GetCurrentSolutionAsync", "System.Threading.CancellationToken", "GetCurrentSolutionAsync"),
        new("RoslynSentinel.Common.ISolutionProvider", "GetSolutionFolderItems", "", "GetSolutionFolderItems"),
        new("RoslynSentinel.Common.ISolutionProvider", "GetSolutionRoot", "", "GetSolutionRoot"),
        new("RoslynSentinel.Common.ISolutionProvider", "ResolveFromWire", "System.String", "ResolveFromWire"),
        new("RoslynSentinel.Common.ISolutionProvider", "WaitForLoadAsync", "System.TimeSpan, System.Threading.CancellationToken", "WaitForLoadAsync"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_BaseRepoDirectory", "", "get_BaseRepoDirectory"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_CurrentSolution", "", "get_CurrentSolution"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_LoadState", "", "get_LoadState"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_ProjectCount", "", "get_ProjectCount"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_SolutionLoadStatus", "", "get_SolutionLoadStatus"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_SolutionPath", "", "get_SolutionPath"),
        new("RoslynSentinel.Common.ISolutionProvider", "get_WorkspaceVersion", "", "get_WorkspaceVersion"),
        new("RoslynSentinel.Common.ISolutionProvider", "set_BaseRepoDirectory", "System.String", "set_BaseRepoDirectory"),
        new("RoslynSentinel.Common.ISolutionProvider", "set_SolutionPath", "System.String", "set_SolutionPath"),
        new("RoslynSentinel.Common.ISymbolResolver", "ResolveFromWireAsync", "System.String, System.String, System.Threading.CancellationToken, System.Func<System.String, System.String>", "ResolveFromWireAsync"),
        new("RoslynSentinel.Common.IUnrecoverableBreaker", "IsTripped", "", "RoslynSentinel.Common.IUnrecoverableBreaker.IsTripped"),
        new("RoslynSentinel.Common.IUnrecoverableBreaker", "StateMessage", "", "RoslynSentinel.Common.IUnrecoverableBreaker.StateMessage"),
        new("RoslynSentinel.Common.IUnrecoverableBreaker", "Trip", "System.String, System.String, System.String", "RoslynSentinel.Common.IUnrecoverableBreaker.Trip"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "ClearExternalFileChanges", "", "ClearExternalFileChanges"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "ClearExternalFileChanges", "System.Collections.Generic.IReadOnlyCollection<System.String>", "ClearExternalFileChanges"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "ClearSessionHalt", "", "ClearSessionHalt"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetContentExternalFileChangesAsync", "System.Threading.CancellationToken", "GetContentExternalFileChangesAsync"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetDiagnostics", "", "GetDiagnostics"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetExternalFileChanges", "", "GetExternalFileChanges"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetHealthComponents", "", "GetHealthComponents"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetWorkspaceLoadErrors", "", "GetWorkspaceLoadErrors"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "GetWorkspaceStatus", "", "GetWorkspaceStatus"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "IsSessionHalted", "", "IsSessionHalted"),
        new("RoslynSentinel.Common.IWorkspaceHealthReporter", "RegisterOwnWrites", "System.Collections.Generic.IReadOnlyCollection<System.String>", "RegisterOwnWrites"),
        new("RoslynSentinel.Common.IWorkspaceManager", "Dispose", "", "Dispose"),
        new("RoslynSentinel.Common.IWorkspaceManager", "ResolveByDocCommentIdAsync", "System.String, System.String, System.Threading.CancellationToken", "ResolveByDocCommentIdAsync"),
        new("RoslynSentinel.Common.IWorkspaceManager", "ResolveSymbolAsync", "RoslynSentinel.Common.SymbolHandle, System.Threading.CancellationToken", "ResolveSymbolAsync"),
        new("RoslynSentinel.Common.IWorkspaceManager", "SetTestSolution", "Microsoft.CodeAnalysis.Solution", "SetTestSolution"),
        new("RoslynSentinel.Common.IWorkspaceManager", "TrackSymbol", "System.String, RoslynSentinel.Common.SymbolHandle", "TrackSymbol"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "ApplyProposedChangesAsync", "System.Collections.Generic.Dictionary<RoslynSentinel.Common.FilePathWrapper, System.String>, System.Int32, System.Boolean, System.Boolean, System.IProgress<RoslynSentinel.Common.EngineProgress>, System.Threading.CancellationToken, System.Collections.Generic.IReadOnlyCollection<RoslynSentinel.Common.FilePathWrapper>, System.Boolean, System.String, RoslynSentinel.Common.StaleReadPolicy, System.Boolean", "ApplyProposedChangesAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "CachePendingChangeset", "RoslynSentinel.Common.DocumentChangeSet, System.Int32, System.Boolean", "CachePendingChangeset"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "FlushPendingFoldsAsync", "System.Threading.CancellationToken", "FlushPendingFoldsAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.String, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.String, System.TimeSpan, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "LoadSolutionAsync", "System.String, System.Threading.CancellationToken", "LoadSolutionAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "RemoveDocumentByPathAsync", "RoslynSentinel.Common.FilePathWrapper, System.Threading.CancellationToken", "RemoveDocumentByPathAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "RetryFailedChangesAsync", "System.Collections.Generic.List<System.String>, System.Int32, System.Threading.CancellationToken", "RetryFailedChangesAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "SyncFileFromDiskIfStaleAsync", "RoslynSentinel.Common.FilePathWrapper, System.Threading.CancellationToken", "SyncFileFromDiskIfStaleAsync"),
        new("RoslynSentinel.Common.IWorkspaceMutator", "TakePendingChangeset", "System.String", "TakePendingChangeset"),
        new("RoslynSentinel.Common.IWorkspaceReader", "GetCompilationAsync", "Microsoft.CodeAnalysis.ProjectId, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken", "GetCompilationAsync"),
        new("RoslynSentinel.Common.IWorkspaceReader", "GetDocumentAsync", "RoslynSentinel.Common.FilePathWrapper, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken", "GetDocumentAsync"),
        new("RoslynSentinel.Common.IWorkspaceReader", "GetDocumentTextAsync", "RoslynSentinel.Common.FilePathWrapper, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken", "GetDocumentTextAsync"),
        new("RoslynSentinel.Common.IWorkspaceReader", "GetDocumentsAsync", "RoslynSentinel.Common.DocumentScope, RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken", "GetDocumentsAsync"),
        new("RoslynSentinel.Common.IWorkspaceReader", "GetSolutionAsync", "RoslynSentinel.Common.ReadSource, System.Threading.CancellationToken", "GetSolutionAsync"),
        new("RoslynSentinel.Common.IWorkspaceReloadFailureProvider", "get_ReloadFailure", "", "get_ReloadFailure"),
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
                Assert.That(target.DeclaringType, Is.EqualTo(manager));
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
