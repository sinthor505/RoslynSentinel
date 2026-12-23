using System.Reflection;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

public class OperationContextShapeTests
{
    private const BindingFlags PublicMembers = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    [Test]
    public void DeliveryMembers_LiveOnToolCallContext_NotOnOperationContext()
    {
        string[] deliveryMembers = ["Arguments", "Response", "Detached", "Detach", "DetachCurrent"];

        foreach (var name in deliveryMembers)
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(typeof(OperationContext).GetMember(name, PublicMembers), Is.Empty, name);
                Assert.That(typeof(ToolCallContext).GetMember(name, PublicMembers), Is.Not.Empty, name);
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeof(IDetachedPayloadSource).IsAssignableFrom(typeof(ToolCallContext)), Is.True);
            Assert.That(typeof(IDetachedPayloadSource).IsAssignableFrom(typeof(OperationContext)), Is.False);
        }
    }

    [Test]
    public void ToolCallContext_DerivesFromOperationContext_AndKeepsTheConstructorShape()
    {
        var expectedParameters = new[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(long) };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(typeof(OperationContext).IsAssignableFrom(typeof(ToolCallContext)), Is.True);

            foreach (var type in new[] { typeof(OperationContext), typeof(ToolCallContext) })
            {
                var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
                Assert.That(constructors, Has.Length.EqualTo(1), type.Name);
                Assert.That(
                    constructors[0].GetParameters().Select(parameter => parameter.ParameterType).ToArray(),
                    Is.EqualTo(expectedParameters),
                    type.Name);
            }
        }
    }

    [Test]
    public void PublicMemberNames_NameNoToolOrWireConcept()
    {
        var memberNames = typeof(OperationContext)
            .GetMembers(PublicMembers | BindingFlags.DeclaredOnly)
            .Select(member => member.Name)
            .ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(memberNames, Does.Contain("OperationName"));
            Assert.That(
                memberNames.Where(name => name.Contains("Tool") || name.Contains("Wire") || name.Contains("Envelope")),
                Is.Empty);
        }
    }
}
