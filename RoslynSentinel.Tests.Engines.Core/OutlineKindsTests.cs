using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>Pins the single outline kind-name definition shared by the outline walk and ListAll (plan Q10, T2).</summary>
[TestFixture]
[Category("OutlineKinds")]
public class OutlineKindsTests
{
    [Test]
    public void FromListAllKind_MapsEveryKind_AndAllIsNull()
    {
        var expected = new Dictionary<ListAllKind, string>
        {
            [ListAllKind.@namespace] = OutlineKinds.Namespace,
            [ListAllKind.@class] = OutlineKinds.Class,
            [ListAllKind.@interface] = OutlineKinds.Interface,
            [ListAllKind.method] = OutlineKinds.Method,
            [ListAllKind.property] = OutlineKinds.Property,
            [ListAllKind.@struct] = OutlineKinds.Struct,
            [ListAllKind.record] = OutlineKinds.Record,
            [ListAllKind.@enum] = OutlineKinds.Enum,
            [ListAllKind.enumMember] = OutlineKinds.EnumMember,
            [ListAllKind.constructor] = OutlineKinds.Constructor,
            [ListAllKind.field] = OutlineKinds.Field,
            [ListAllKind.@event] = OutlineKinds.Event,
            [ListAllKind.indexer] = OutlineKinds.Indexer,
            [ListAllKind.@operator] = OutlineKinds.Operator,
            [ListAllKind.conversion] = OutlineKinds.Conversion,
            [ListAllKind.destructor] = OutlineKinds.Destructor,
            [ListAllKind.@delegate] = OutlineKinds.Delegate,
        };

        Assert.That(OutlineKinds.FromListAllKind(ListAllKind.all), Is.Null);
        foreach (var (kind, name) in expected)
        {
            Assert.That(OutlineKinds.FromListAllKind(kind), Is.EqualTo(name), kind.ToString());
        }

        // The table must cover every non-all kind, so a new ListAllKind member fails this test until it is mapped.
        Assert.That(expected.Keys, Is.EquivalentTo(Enum.GetValues<ListAllKind>().Where(k => k != ListAllKind.all)));
        Assert.That(OutlineKinds.FromListAllKind(ListAllKind.enumMember), Is.EqualTo("enum member"));
    }

    [Test]
    public void All_HasSeventeenDistinctKindNames_AndDelegateIsNotATypeKind()
    {
        Assert.That(OutlineKinds.All, Has.Count.EqualTo(17));
        Assert.That(OutlineKinds.All.Distinct().Count(), Is.EqualTo(17));
        Assert.That(OutlineKinds.IsTypeKind(OutlineKinds.Delegate), Is.False);
    }
}
