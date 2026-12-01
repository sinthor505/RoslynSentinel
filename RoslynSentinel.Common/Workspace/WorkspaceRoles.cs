namespace RoslynSentinel.Common;

/// <summary>
/// The single sanctioned role lookup for static code that holds only an IWorkspaceManager.
/// </summary>
// TODO remove when ValidateAndApplyHelper becomes an injected service (follow-up F-P1a in plan_pwm_di_role_registration)
internal static class WorkspaceRoles
{
    internal static T? Of<T>(IWorkspaceManager? workspaceManager) where T : class => workspaceManager as T;
}
