// Shape of the exception family in RoslynSentinel.Common.ErrorVocabulary (plan_exception_taxonomy.md, T2).
//
// The family is found by reflection over the RoslynSentinel.* assembly closure of Server.Advanced, loaded by
// name, so the check does not depend on what the test host happens to have loaded already. Only product
// assemblies are loaded; non-product references are never touched.

using System.Reflection;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ExceptionFamilyShapeTests
{
    // The nine kinds plus the direct children that are not kinds.
    private static readonly string[] DirectChildNames =
    {
        "NotFoundException",
        "InvalidArgumentException",
        "AmbiguousTargetException",
        "TargetIneligibleException",
        "PreconditionNotMetException",
        "TimedOutException",
        "OperationNotImplementedException",
        "EditRefusedException",
        "OperationBlockedException",
        "MatchedLooserTierException",
        "BuildNotRunException",
        "BuildFailedException",
        "TestRunFailedException",
        "TestRunNotRunException",
        "TestInstanceException",
        "ResultErrorException",
        "SubAgentLaunchException",
        "PartialWriteException",
        // Like BuildFailedException: the operation ran and failed. Not a lookup miss, not a precondition, not a gate block.
        "SolutionLoadFailedException",
    };

    // (child, parent) rows from the design table of plan_exception_taxonomy.md.
    private static readonly (string Child, string Parent)[] ParentRows =
    {
        ("GlobSyntaxException", "InvalidArgumentException"),
        ("ExtractionRefusedException", "TargetIneligibleException"),
        ("AsyncBridgePreconditionException", "TargetIneligibleException"),
        ("SolutionNotLoadedException", "PreconditionNotMetException"),
        ("NoProjectsException", "PreconditionNotMetException"),
        ("SolutionLoadTimeoutException", "TimedOutException"),
        ("UnresolvedCallSitesException", "EditRefusedException"),
        ("MoveSetRefusedException", "EditRefusedException"),
        ("DiffApplyException", "EditRefusedException"),
        ("BatchEditException", "EditRefusedException"),
        ("SessionHaltedException", "OperationBlockedException"),
        ("MutationBreakerOpenException", "OperationBlockedException"),
        ("BuildGateBusyException", "OperationBlockedException"),
        ("GitFailedException", "OperationBlockedException"),
    };

    private static readonly string[] ForbiddenNameParts = { "Tool", "Mcp", "Wire" };

    private static IReadOnlyList<Assembly> LoadProductAssemblies()
    {
        var byName = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push("RoslynSentinel.Server.Advanced");
        while (pending.Count > 0)
        {
            var name = pending.Pop();
            if (byName.ContainsKey(name))
            {
                continue;
            }

            var assembly = Assembly.Load(name);
            byName[name] = assembly;
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is { } referenceName && referenceName.StartsWith("RoslynSentinel.", StringComparison.Ordinal))
                {
                    pending.Push(referenceName);
                }
            }
        }

        return byName.Values.ToList();
    }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    // The family: SentinelException itself and every class deriving from it, directly or not.
    private static IReadOnlyList<Type> FamilyTypes()
    {
        var root = typeof(SentinelException);
        return LoadProductAssemblies()
            .SelectMany(TypesOf)
            .Where(t => t.IsClass && (t == root || t.IsSubclassOf(root)))
            .Distinct()
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();
    }

    private static Type Resolve(IReadOnlyList<Type> family, string simpleName)
    {
        var matches = family.Where(t => t.Name == simpleName).ToList();
        Assert.That(matches, Has.Count.EqualTo(1), $"family type {simpleName} must exist exactly once in the loaded family");
        return matches[0];
    }

    private static IEnumerable<Type> AncestorsOf(Type type)
    {
        for (var baseType = type.BaseType; baseType is not null; baseType = baseType.BaseType)
        {
            yield return baseType;
        }
    }

    [Test]
    public void EveryFamilyType_HasANeutralName()
    {
        var offenders = FamilyTypes()
            .Where(t => ForbiddenNameParts.Any(part => t.Name.Contains(part, StringComparison.Ordinal)))
            .Select(t => t.FullName)
            .ToList();

        Assert.That(offenders, Is.Empty, "family types whose name contains Tool, Mcp or Wire");
    }

    [Test]
    public void EveryFamilyType_HangsUnderAKindOrIsListed()
    {
        var family = FamilyTypes();
        var root = typeof(SentinelException);
        Assert.That(family, Does.Contain(root), "the family must include SentinelException itself");

        var directChildren = family.Where(t => t.BaseType == root).Select(t => t.Name).ToList();
        Assert.That(directChildren, Is.EquivalentTo(DirectChildNames), "direct children of SentinelException");

        var listed = DirectChildNames.Select(name => Resolve(family, name)).ToHashSet();

        foreach (var (child, parent) in ParentRows)
        {
            var childType = Resolve(family, child);
            var parentType = Resolve(family, parent);
            Assert.That(childType.BaseType, Is.EqualTo(parentType), $"{child} must derive directly from {parent}");
        }

        var stray = family
            .Where(t => t != root && !listed.Contains(t))
            .Where(t => !AncestorsOf(t).Any(ancestor => listed.Contains(ancestor)))
            .Select(t => t.FullName)
            .ToList();

        Assert.That(stray, Is.Empty, "family types that do not hang under a listed direct child");
    }
}
