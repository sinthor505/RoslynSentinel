using System.Xml.Linq;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;

using static RoslynSentinel.Tests.Ratchets.TestSourceScan;

namespace RoslynSentinel.Tests.Ratchets;

// One source file of a test assembly. Text is carried so the self-tests need no files.
internal sealed record ScanSource(string Path, string Text);

// One write to process-wide state. Member is the enclosing member, Write the written API or member, File repo-relative.
internal sealed record ProcessStateWrite(string File, int Line, string Member, string Write, string Fixture, bool Covered);

// A deliberate unguarded write, matched by file, member and write.
internal sealed record AllowedWrite(string File, string Member, string Write, string Reason);

// Ratchet for process-wide writes. In a test assembly that runs fixtures in parallel, a write to process-wide state must sit
// under [NonParallelizable] or [Parallelizable(ParallelScope.None)]: on the class, an outer class or a base class of the same
// assembly, or, for a write inside a test method, on that method. The scan is syntactic: it does not see writes made through
// shared helpers or by production code during a test. There is no baseline file; deliberate exceptions are in Allowlist.
// TODO: a method-level [NonParallelizable] is accepted, but under ParallelScope.Fixtures it does not keep the method from
// running beside other fixtures (seen on CallBuilderTests); require the marker on the class.
[TestFixture]
[Category("Ratchet")]
public class ProcessStateWriteRatchetTests
{
    private const string AnyMember = "*";

    private static readonly string[] TestMethodAttributes = { "Test", "TestCase", "TestCaseSource", "Theory" };

    // Written API: receiver type and method name.
    private static readonly string[] WriteInvocations =
    {
        "Environment.SetEnvironmentVariable",
        "ToolCallTranscript.UseTestHostDefaults",
        "LaunchBuildMarker.ResetEnvelopeWarningForTests",
        "FileMoveMemory.Shared.Record",
        "FileMoveMemory.Shared.Clear",
    };

    // Assigned member: type and member name, or type and AnyMember.
    private static readonly string[] WriteAssignments =
    {
        "StartupSettings.EnvironmentReader",
        "StartupSettings.EnvironmentNames",
        "ChangedContentOptions.InlineOnApply",
        "ToolCallHint.Current",
        "ModelAgentRunner.ThinkingDefault",
        "RepoQueryProvider.Current",
        "SolutionRestore.AmbientRestore",
        "ReadEnvelopeThresholds." + AnyMember,
    };

    private static readonly AllowedWrite[] Allowlist =
    {
        new(
            "RoslynSentinel.Tests.Git/GitCommitSeamParityTests.cs",
            "SpawnedGitCommandsAsync",
            "Environment.SetEnvironmentVariable",
            "GIT_TRACE2_EVENT: stray trace lines are filtered by GUID directory."),
        new(
            "RoslynSentinel.Tests.Server/ServerAssemblySetUp.cs",
            "LoadServerAssembly",
            "ToolCallTranscript.UseTestHostDefaults",
            "Assembly setup, before any test."),
        new(
            "RoslynSentinel.Tests.Tools.Experimental/ServerAssemblySetUp.cs",
            "LoadServerAssembly",
            "ToolCallTranscript.UseTestHostDefaults",
            "Assembly setup, before any test."),
        new(
            "RoslynSentinel.Tests/TestHostAmbientDefaults.cs",
            "Apply",
            "SolutionRestore.AmbientRestore",
            "Assembly setup, before any test."),
        new(
            "RoslynSentinel.Tests.Git/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Engines.Basic/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Engines.Analysis/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Engines.Modernization/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Engines.Core/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Common/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Ratchets/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Services.Basic/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
        new(
            "RoslynSentinel.Tests.Tools.Basic/LeakDetectorSetUp.cs",
            "InstallRepoQueryProvider",
            "RepoQueryProvider.Current",
            "One-time ??= install."),
    };

    private static readonly Lazy<IReadOnlyList<IReadOnlyList<ScanSource>>> RepoAssemblies = new(LoadTestAssemblies);

    private static readonly Lazy<IReadOnlyList<ProcessStateWrite>> RepoWrites =
        new(() => RepoAssemblies.Value.SelectMany(Scan).Distinct().ToList());

    [Test]
    public void ParallelAssemblies_HaveNoUnguardedWrites()
    {
        var problems = RepoWrites.Value
            .Where(write => !write.Covered && !Allowlist.Any(allowed => Matches(allowed, write)))
            .OrderBy(write => write.File, StringComparer.Ordinal)
            .ThenBy(write => write.Line)
            .Select(write => $"{write.File}:{write.Line} {write.Fixture}.{write.Member} writes {write.Write}")
            .ToList();

        Assert.That(
            problems,
            Is.Empty,
            "Process-wide writes in a parallel test assembly need [NonParallelizable] (on the class; on the method only for a write inside a test method), "
            + "or the state must be passed in instead:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Test]
    public void Scan_FlagsWriteInUnmarkedFixture()
    {
        var writes = ScanParallel("""
            public class UnmarkedTests
            {
                [Test]
                public void Writes() => Environment.SetEnvironmentVariable("A", "1");
            }
            """);

        Assert.That(writes, Has.Count.EqualTo(1));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(writes[0].Covered, Is.False);
            Assert.That(writes[0].Member, Is.EqualTo("Writes"));
            Assert.That(writes[0].Fixture, Is.EqualTo("UnmarkedTests"));
            Assert.That(writes[0].Write, Is.EqualTo("Environment.SetEnvironmentVariable"));
        }
    }

    [Test]
    public void Scan_AcceptsMethodAttributeForWriteInTestBody()
    {
        var writes = ScanParallel("""
            public class MethodMarkedTests
            {
                [Test]
                [NonParallelizable]
                public void Writes() => Environment.SetEnvironmentVariable("A", "1");
            }
            """);

        Assert.That(writes, Has.Count.EqualTo(1));
        Assert.That(writes[0].Covered, Is.True);
    }

    [Test]
    public void Scan_RequiresClassAttributeForSetupOrHelperWrite()
    {
        var writes = ScanParallel("""
            public class HelperWriteTests
            {
                [Test]
                [NonParallelizable]
                public void Runs() => Change();

                private static void Change() => FooOptions.Configure([]);
            }
            """);

        Assert.That(writes.Where(write => !write.Covered).ToList(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Scan_HonoursNestedAndBaseClassAttributes()
    {
        var writes = ScanParallel(
            """
            [NonParallelizable]
            public class OuterTests
            {
                public class Inner
                {
                    [SetUp]
                    public void SetUp() => ToolCallHint.Current = null;
                }
            }

            [Parallelizable(ParallelScope.None)]
            public abstract class MarkedBase
            {
            }
            """,
            """
            public class DerivedTests : MarkedBase
            {
                [TearDown]
                public void TearDown() => ReadEnvelopeThresholds.MaxLines = 1;
            }
            """);

        Assert.That(writes, Has.Count.EqualTo(2));
        Assert.That(writes.Where(write => !write.Covered), Is.Empty);
    }

    [Test]
    public void Scan_SeesNullCoalescingAssignment()
    {
        var writes = ScanParallel("""
            public class CoalesceTests
            {
                private static void Install() => RoslynSentinel.Common.RepoQueryProvider.Current ??= null;
            }
            """);

        Assert.That(writes.Where(write => !write.Covered).ToList(), Has.Count.EqualTo(1));
        Assert.That(writes[0].Write, Is.EqualTo("RepoQueryProvider.Current"));
    }

    [Test]
    public void Scan_SkipsAssemblyWithoutParallelizable()
    {
        var writes = Scan(
        [
            new ScanSource("AssemblyInfo.cs", "using NUnit.Framework;"),
            new ScanSource("Tests.cs", """
                public class SerialAssemblyTests
                {
                    [Test]
                    public void Writes() => Environment.SetEnvironmentVariable("A", "1");
                }
                """),
        ]);

        Assert.That(writes, Is.Empty);
    }

    [Test]
    public void Allowlist_EveryEntryStillMatchesAWrite()
    {
        var stale = Allowlist
            .Where(allowed => !RepoWrites.Value.Any(write => Matches(allowed, write)))
            .Select(allowed => $"{allowed.File} {allowed.Member} {allowed.Write}")
            .ToList();

        Assert.That(stale, Is.Empty, "Remove stale allowlist entries:" + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    [Test]
    public void Scan_IsNotVacuous()
    {
        var parallelAssemblies = RepoAssemblies.Value.Count(IsParallelAssembly);
        var covered = RepoWrites.Value.Count(write => write.Covered);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parallelAssemblies, Is.GreaterThan(1), "No parallel test assemblies were found.");
            Assert.That(covered, Is.GreaterThan(0), "No covered writes were found.");
        }
    }

    // Returns every write of one assembly, or nothing when no source declares [assembly: Parallelizable].
    internal static IReadOnlyList<ProcessStateWrite> Scan(IReadOnlyList<ScanSource> assemblySources)
    {
        if (!IsParallelAssembly(assemblySources))
        {
            return [];
        }

        var roots = assemblySources
            .Select(source => CSharpSyntaxTree.ParseText(source.Text, path: source.Path).GetRoot())
            .ToList();
        var types = roots
            .SelectMany(root => root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            .ToLookup(type => type.Identifier.ValueText, StringComparer.Ordinal);

        var writes = new List<ProcessStateWrite>();
        foreach (var root in roots)
        {
            foreach (var node in root.DescendantNodes())
            {
                var written = WrittenState(node);
                if (written is null)
                {
                    continue;
                }

                var type = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
                var member = node.Ancestors().OfType<MemberDeclarationSyntax>()
                    .FirstOrDefault(candidate => candidate is not BaseTypeDeclarationSyntax);
                var covered = (type is not null && IsTypeCovered(type, types, new HashSet<string>(StringComparer.Ordinal)))
                    || (member is MethodDeclarationSyntax method && IsTestMethod(method) && IsSerial(method.AttributeLists));
                writes.Add(new ProcessStateWrite(
                    root.SyntaxTree.FilePath,
                    node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    MemberName(member),
                    written,
                    type?.Identifier.ValueText ?? string.Empty,
                    covered));
            }
        }

        return writes;
    }

    private static IReadOnlyList<ProcessStateWrite> ScanParallel(params string[] sources)
    {
        var assembly = new List<ScanSource> { new("AssemblyInfo.cs", "[assembly: Parallelizable(ParallelScope.Fixtures)]") };
        assembly.AddRange(sources.Select((text, index) => new ScanSource($"Source{index}.cs", text)));
        return Scan(assembly);
    }

    private static bool Matches(AllowedWrite allowed, ProcessStateWrite write) =>
        allowed.File == write.File && allowed.Member == write.Member && allowed.Write == write.Write;

    private static bool IsParallelAssembly(IReadOnlyList<ScanSource> sources) =>
        sources.Any(source => source.Text.Contains("Parallelizable", StringComparison.Ordinal)
            && CSharpSyntaxTree.ParseText(source.Text).GetRoot() is CompilationUnitSyntax unit
            && unit.AttributeLists.Any(list => list.Target?.Identifier.ValueText == "assembly"
                && list.Attributes.Any(attribute => IsNamed(ShortName(attribute.Name.ToString()), "Parallelizable"))));

    // The written API or member as "Type.Member", or null when the node writes no tracked state.
    private static string? WrittenState(SyntaxNode node)
    {
        if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access })
        {
            var receiver = DottedNames(access.Expression);
            if (receiver.Count == 0)
            {
                return null;
            }

            var method = access.Name.Identifier.ValueText;
            var type = receiver[^1];
            var isConfigure = method.StartsWith("Configure", StringComparison.Ordinal)
                && (type == "StartupSettings" || (type.EndsWith("Options", StringComparison.Ordinal) && char.IsUpper(type[0])));
            if (isConfigure)
            {
                return $"{type}.{method}";
            }

            var full = string.Join('.', receiver) + "." + method;
            return WriteInvocations.FirstOrDefault(api => full == api || full.EndsWith("." + api, StringComparison.Ordinal));
        }

        if (node is AssignmentExpressionSyntax assignment
            && assignment.Kind() is SyntaxKind.SimpleAssignmentExpression
                or SyntaxKind.CoalesceAssignmentExpression
                or SyntaxKind.AddAssignmentExpression)
        {
            var target = DottedNames(assignment.Left);
            if (target.Count < 2)
            {
                return null;
            }

            var type = target[^2];
            var written = $"{type}.{target[^1]}";
            return WriteAssignments.Contains(written) || WriteAssignments.Contains($"{type}.{AnyMember}") ? written : null;
        }

        return null;
    }

    // The identifiers of a dotted expression such as global::A.B.C, or empty when it holds anything else.
    private static List<string> DottedNames(ExpressionSyntax expression)
    {
        var names = new List<string>();
        var current = expression;
        while (current is MemberAccessExpressionSyntax access)
        {
            names.Insert(0, access.Name.Identifier.ValueText);
            current = access.Expression;
        }

        switch (current)
        {
            case SimpleNameSyntax simple:
                names.Insert(0, simple.Identifier.ValueText);
                return names;
            case AliasQualifiedNameSyntax alias:
                names.Insert(0, alias.Name.Identifier.ValueText);
                return names;
            default:
                return [];
        }
    }

    // Looks at every partial part of the type, then its outer types and its base classes declared in the same assembly.
    private static bool IsTypeCovered(TypeDeclarationSyntax declaration, ILookup<string, TypeDeclarationSyntax> types, HashSet<string> seen)
    {
        var name = declaration.Identifier.ValueText;
        var outer = declaration.Parent as TypeDeclarationSyntax;
        if (outer is not null && IsTypeCovered(outer, types, seen))
        {
            return true;
        }

        if (!seen.Add(name))
        {
            return false;
        }

        var parts = types[name].Where(part => FullTypeName(part) == FullTypeName(declaration)).ToList();
        if (parts.Any(part => IsSerial(part.AttributeLists)))
        {
            return true;
        }

        return parts
            .SelectMany(part => part.BaseList?.Types ?? default)
            .Select(baseType => ShortName(baseType.Type.ToString()).Split('<')[0])
            .SelectMany(baseName => types[baseName])
            .Any(baseDeclaration => IsTypeCovered(baseDeclaration, types, seen));
    }

    private static string FullTypeName(TypeDeclarationSyntax declaration) =>
        string.Join('.', declaration.AncestorsAndSelf()
            .Select(node => node switch
            {
                BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
                BaseNamespaceDeclarationSyntax space => space.Name.ToString(),
                _ => null,
            })
            .Where(part => part is not null)
            .Reverse());

    private static bool IsSerial(SyntaxList<AttributeListSyntax> lists) =>
        lists.SelectMany(list => list.Attributes).Any(attribute =>
        {
            var name = ShortName(attribute.Name.ToString());
            return IsNamed(name, "NonParallelizable")
                || (IsNamed(name, "Parallelizable")
                    && attribute.ArgumentList?.Arguments.Any(argument => argument.Expression.ToString().EndsWith("ParallelScope.None", StringComparison.Ordinal)) == true);
        });

    private static bool IsNamed(string attributeName, string expected) =>
        attributeName == expected || attributeName == expected + "Attribute";

    private static bool IsTestMethod(MethodDeclarationSyntax method) =>
        AttributeNames(method.AttributeLists).Any(name => TestMethodAttributes.Any(expected => IsNamed(name, expected)));

    private static string MemberName(MemberDeclarationSyntax? member) => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        BaseFieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.ValueText,
        _ => string.Empty,
    };

    // The sources of every RoslynSentinel.Tests* project, including files linked by <Compile Include>.
    private static IReadOnlyList<IReadOnlyList<ScanSource>> LoadTestAssemblies()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var assemblies = new List<IReadOnlyList<ScanSource>>();
        foreach (var projectDir in Directory.EnumerateDirectories(repo, "RoslynSentinel.Tests*"))
        {
            var files = EnumerateCsFiles(repo, projectDir).ToList();
            foreach (var project in Directory.EnumerateFiles(projectDir, "*.csproj"))
            {
                files.AddRange(XDocument.Load(project).Descendants()
                    .Where(element => element.Name.LocalName == "Compile")
                    .Select(element => element.Attribute("Include")?.Value)
                    .OfType<string>()
                    .Select(include => Path.GetFullPath(Path.Combine(projectDir, include.Replace('\\', Path.DirectorySeparatorChar)))));
            }

            assemblies.Add(files
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(file => new ScanSource(Path.GetRelativePath(repo, file).Replace('\\', '/'), File.ReadAllText(file)))
                .ToList());
        }

        return assemblies;
    }
}
