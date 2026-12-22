using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Support.Basic;

/// <summary>
/// Names the object the container must hand a consumer for each of the five kernel-dependent roles:
/// the manager's LoadTracking accessor for the load roles, its EditAttribution accessor for the edit roles.
/// </summary>
public static class RoleHolder
{
    public static object For(Type role, IWorkspaceManager manager)
    {
        if (role == typeof(IWorkspaceReloadFailureProvider)
            || role == typeof(IBackgroundReloadSource)
            || role == typeof(IEdgeGateLeaseSource))
        {
            return manager.LoadTracking;
        }

        if (role == typeof(IEditAttributionLedgerProvider) || role == typeof(IEditEffectIndexProvider))
        {
            return manager.EditAttribution;
        }

        throw new ArgumentOutOfRangeException(nameof(role), role, "Not one of the five kernel-dependent role interfaces.");
    }
}
