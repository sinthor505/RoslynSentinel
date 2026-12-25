using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using NUnit.Framework;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

[TestFixture]
public class MissingTargetKindsTests
{
    private static List<string> ConstantValues() =>
        typeof(MissingTargetKinds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

    private static (string Name, IReadOnlySet<string> Set)[] NamedSets() =>
    [
        (nameof(MissingTargetKinds.FileKinds), MissingTargetKinds.FileKinds),
        (nameof(MissingTargetKinds.SymbolKinds), MissingTargetKinds.SymbolKinds),
        (nameof(MissingTargetKinds.UnmappedKinds), MissingTargetKinds.UnmappedKinds),
    ];

    [Test]
    public void EveryConstant_IsInExactlyOneSet()
    {
        var offenders = new List<string>();
        foreach (var value in ConstantValues())
        {
            var memberships = NamedSets()
                .Where(s => s.Set.Contains(value))
                .Select(s => s.Name)
                .ToList();
            if (memberships.Count != 1)
            {
                offenders.Add($"'{value}' is in {memberships.Count} sets [{string.Join(", ", memberships)}]");
            }
        }

        Assert.That(offenders, Is.Empty,
            "Each MissingTargetKinds constant must be in exactly one of FileKinds, SymbolKinds, UnmappedKinds:\n"
            + string.Join("\n", offenders));
    }

    [Test]
    public void EverySetMember_HasAConstant()
    {
        var values = new HashSet<string>(ConstantValues(), StringComparer.OrdinalIgnoreCase);
        var offenders = new List<string>();
        foreach (var (name, set) in NamedSets())
        {
            foreach (var member in set)
            {
                if (!values.Contains(member))
                {
                    offenders.Add($"{name} member '{member}' has no matching MissingTargetKinds constant");
                }
            }
        }

        Assert.That(offenders, Is.Empty, string.Join("\n", offenders));
    }
}
