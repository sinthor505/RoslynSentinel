using System.Reflection;
using System.Text.RegularExpressions;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Server;

// Keeps the $WireShapeKeys block of scripts/roslynsentinel-wireshape.ps1 in step with the C# wire key constants:
// every entry must name a public const string on WireKeys or WireShapeKeys with the same value.
[TestFixture]
public class WireShapeScriptKeysTests
{
    private const string ScriptRelativePath = "scripts/roslynsentinel-wireshape.ps1";

    private static readonly Regex BlockRegex = new(
        @"^\$WireShapeKeys = @\{[ \t]*\r?$(?<body>.*?)^\}[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex EntryRegex = new(
        @"^[ \t]*(?<name>[A-Za-z][A-Za-z0-9]*)[ \t]*=[ \t]*'(?<value>[^']*)'[ \t]*\r?$",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    [Test]
    public void ScriptKeyBlockIsFoundAndHasEntries()
    {
        var entries = ReadScriptEntries();

        Assert.That(entries, Is.Not.Empty);
    }

    [Test]
    public void EveryScriptKeyMatchesAWireConstant()
    {
        var constants = ReadWireConstants();
        var failures = new List<string>();

        foreach (var (name, value) in ReadScriptEntries())
        {
            if (!constants.TryGetValue(name, out var constant))
            {
                failures.Add($"{name}: no public const string on WireKeys or WireShapeKeys");
            }
            else if (!string.Equals(constant, value, StringComparison.Ordinal))
            {
                failures.Add($"{name}: script value '{value}' differs from constant value '{constant}'");
            }
        }

        Assert.That(failures, Is.Empty);
    }

    private static List<(string Name, string Value)> ReadScriptEntries()
    {
        var path = Path.Combine(RepoRootLocator.Find(AppContext.BaseDirectory), ScriptRelativePath);
        var text = File.ReadAllText(path);

        var block = BlockRegex.Match(text);
        Assert.That(block.Success, Is.True, "The $WireShapeKeys block was not found in the helper script.");

        var entries = new List<(string Name, string Value)>();
        foreach (Match entry in EntryRegex.Matches(block.Groups["body"].Value))
        {
            entries.Add((entry.Groups["name"].Value, entry.Groups["value"].Value));
        }

        Assert.That(entries, Is.Not.Empty, "The $WireShapeKeys block has no entries.");
        return entries;
    }

    private static Dictionary<string, string> ReadWireConstants()
    {
        var constants = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in new[] { typeof(WireKeys), typeof(WireShapeKeys) })
        {
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.IsLiteral && field.FieldType == typeof(string))
                {
                    constants[field.Name] = (string)field.GetRawConstantValue()!;
                }
            }
        }

        return constants;
    }
}
