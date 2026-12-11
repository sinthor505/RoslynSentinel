using System.Reflection;
using NUnit.Framework;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

// Version pins (D20): a Roslyn bump that changes the reflected shape fails here, not at runtime.
[TestFixture]
public class ReflectionPinTests
{
    [Test]
    public void ExtractInterfaceOptionsResultMatchesTheReflectedShape()
    {
        var features = typeof(Microsoft.CodeAnalysis.Completion.CompletionService).Assembly;
        Assert.That(features.GetName().Name, Is.EqualTo("Microsoft.CodeAnalysis.Features"));

        var optionsType = features.GetType("Microsoft.CodeAnalysis.ExtractInterface.ExtractInterfaceOptionsResult");
        Assert.That(optionsType, Is.Not.Null);

        var constructors = optionsType!.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var shapes = constructors.Select(c => c.GetParameters().Select(p => p.ParameterType.Name).ToArray()).ToList();
        Assert.That(shapes, Has.Some.EqualTo(new[] { "Boolean", "ImmutableArray`1", "String", "String", "ExtractLocation" }));

        var matching = constructors.Single(c => c.GetParameters().Select(p => p.ParameterType.Name).SequenceEqual(["Boolean", "ImmutableArray`1", "String", "String", "ExtractLocation"]));
        var membersParameter = matching.GetParameters()[1].ParameterType;
        Assert.That(membersParameter.GetGenericArguments().Single().Name, Is.EqualTo("ISymbol"));

        var locationType = optionsType.GetNestedType("ExtractLocation", BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(locationType, Is.Not.Null);
        Assert.That(locationType!.IsEnum, Is.True);
        Assert.That(Enum.GetNames(locationType), Does.Contain("NewFile"));
    }

    // RoslynFeatureRunner.ConvertOperationsAsync ignores this internal operation by type full name (it only moves the editor caret), so a Roslyn bump that renames it must fail here.
    [Test]
    public void DocumentNavigationOperationTypeStillExistsUnderItsPinnedName()
    {
        var features = typeof(Microsoft.CodeAnalysis.Completion.CompletionService).Assembly;
        Assert.That(features.GetName().Name, Is.EqualTo("Microsoft.CodeAnalysis.Features"));

        var operationType = features.GetType("Microsoft.CodeAnalysis.CodeActions.DocumentNavigationOperation");
        Assert.That(operationType, Is.Not.Null);
        Assert.That(operationType!.IsSubclassOf(typeof(Microsoft.CodeAnalysis.CodeActions.CodeActionOperation)), Is.True);
    }
}
