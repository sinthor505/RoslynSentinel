using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>A freshly opened MSBuild workspace and the solution it produced, not yet swapped into the kernel.</summary>
// DTO-EXEMPT: replaces the (MSBuildWorkspace Workspace, Solution Solution) tuple that crosses a helper boundary (plan_pwm_p6_loader_and_reload_coordinator checklist item 1); holds live Roslyn objects, never serialized.
internal readonly record struct OpenedWorkspace(MSBuildWorkspace Workspace, Solution Solution);
