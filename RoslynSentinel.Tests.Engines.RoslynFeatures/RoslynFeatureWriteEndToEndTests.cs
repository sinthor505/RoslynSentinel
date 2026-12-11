using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.RoslynFeatures;
using RoslynSentinel.Tests;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

// Deliberate end-to-end disk smoke test (listed in RealWorkspaceManagerRatchetTests). Only a real MSBuild load shows
// multi-target documents (one per TFM) and null FilePath on moved files, which AdhocWorkspace cannot reproduce, so each
// test writes a two-project solution to the scratch root, restores it and loads it through the real manager.
[TestFixture]
[Category("OutOfProcess")]
public class RoslynFeatureWriteEndToEndTests
{
    private const string NoMatchTitle = "no such title";

    private string _root = string.Empty;

    private string SolutionPath => Path.Combine(_root, "Fx.slnx");
    private string AppDir => Path.Combine(_root, "App");
    private string CalcPath => Path.Combine(_root, "Lib", "Calc.cs");
    private string LibMismatchPath => Path.Combine(_root, "Lib", "Mismatch.cs");
    private string AppMismatchPath => Path.Combine(_root, "App", "Mismatch.cs");
    private string MovPath => Path.Combine(_root, "App", "Sub", "Mov.cs");

    [OneTimeSetUp]
    public void OneTimeSetUp() => TestHostAmbientDefaults.Apply();

    [SetUp]
    public void SetUp()
    {
        _root = Path.GetFullPath(Path.Combine(ScratchRoot.Resolve(), "RoslynFeatureWriteEndToEnd", Guid.NewGuid().ToString("N")));
        WriteFixture(_root);
        RestorePackages(SolutionPath, _root);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leaked scratch folder is not a test failure.
        }
    }

    [Test]
    public async Task RefactoringRunsOnLoadedMultiProjectSolution()
    {
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(SolutionPath);
        var committed = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        // Calc.cs exists in both TFM projects of Lib, so the document carries two DocumentIds with the same path.
        var calc = DocumentAt(committed, CalcPath);
        var span = CaretAt(await TextOfAsync(calc), "temp = a + b");
        var offers = await OffersAsync(calc, span, ProviderKeys.InlineTemporary);
        LogOffers("InlineTemporary", offers);
        Assert.That(offers, Is.Not.Empty);

        var result = await Runner().RunRefactoringAsync(calc, span, ProviderKeys.InlineTemporary, new ActionSelector(Title: offers[0].Title), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Is.Not.Empty);
        Assert.That(result.ProjectName, Is.Not.Null);

        await AssertNoCompileErrorsAsync(ApplyChanges(committed, result.Changes));
    }

    [Test]
    public async Task RenameFileAndMoveFile_ProduceTheTypedChangeShapes()
    {
        using var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(SolutionPath);
        var committed = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        // (a) MoveType on a class whose name no longer matches its file name: the rename offer deletes the old file and writes the new one.
        var mismatch = DocumentAt(committed, AppMismatchPath);
        var mismatchText = await TextOfAsync(mismatch);
        var mismatchSpan = CaretAt(mismatchText, "Other");
        var renameOffers = await OffersAsync(mismatch, mismatchSpan, ProviderKeys.MoveType);
        LogOffers("MoveType", renameOffers);
        var rename = renameOffers.Single(o => o.Title.StartsWith("Rename file", StringComparison.Ordinal));

        var renamed = await Runner().RunRefactoringAsync(mismatch, mismatchSpan, ProviderKeys.MoveType, new ActionSelector(Title: rename.Title), CancellationToken.None);

        Assert.That(renamed.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(renamed.DeletePaths, Is.EqualTo(new[] { new FilePathWrapper(AppMismatchPath, _root) }));
        Assert.That(renamed.Changes[new FilePathWrapper(Path.Combine(AppDir, "Other.cs"), _root)], Is.EqualTo(mismatchText));
        Assert.That(renamed.CreatesFiles, Is.True);

        // (b) SyncNamespace on a type whose namespace does not match its folder: the move offer deletes the old file and writes one under the folder the namespace names.
        var mov = DocumentAt(committed, MovPath);
        var movSpan = CaretAt(await TextOfAsync(mov), "App.Elsewhere");
        var moveOffers = await OffersAsync(mov, movSpan, ProviderKeys.SyncNamespace);
        LogOffers("SyncNamespace", moveOffers);
        var move = moveOffers.Single(o => o.Title.StartsWith("Move file", StringComparison.Ordinal));

        var moved = await Runner().RunRefactoringAsync(mov, movSpan, ProviderKeys.SyncNamespace, new ActionSelector(Title: move.Title), CancellationToken.None);

        Assert.That(moved.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(moved.DeletePaths, Does.Contain(new FilePathWrapper(MovPath, _root)));
        Assert.That(moved.CreatesFiles, Is.True);

        var composedFolder = Path.Combine(AppDir, "Elsewhere");
        var added = moved.Changes.Keys.Where(k => IsUnder(k.Absolute, composedFolder)).ToList();
        Assert.That(added, Has.Count.EqualTo(1));
        Assert.That(Path.IsPathRooted(added[0].Absolute), Is.True);
        Assert.That(added[0].Absolute, Does.StartWith(composedFolder + Path.DirectorySeparatorChar).IgnoreCase);

        // (c) The same MoveType rename on a multi-target Lib document: its path is held by two DocumentIds, so the converter refuses it with a typed outcome.
        var libMismatch = DocumentAt(committed, LibMismatchPath);
        var libSpan = CaretAt(await TextOfAsync(libMismatch), "Other");
        var libOffers = await OffersAsync(libMismatch, libSpan, ProviderKeys.MoveType);
        LogOffers("MoveType (Lib)", libOffers);
        var libRename = libOffers.Single(o => o.Title.StartsWith("Rename file", StringComparison.Ordinal));

        var libRenamed = await Runner().RunRefactoringAsync(libMismatch, libSpan, ProviderKeys.MoveType, new ActionSelector(Title: libRename.Title), CancellationToken.None);

        Assert.That(libRenamed.Outcome, Is.EqualTo(FeatureOutcome.UnsupportedChange));
        Assert.That(libRenamed.DeletePaths, Is.Empty);
        Assert.That(libRenamed.Changes, Is.Empty);
    }

    private static RoslynFeatureRunner Runner() => new(RoslynFeatureHost.Instance);

    // Runs with a selector that matches nothing and returns the offered actions, so a test can select one by its real title.
    private static async Task<IReadOnlyList<ActionOffer>> OffersAsync(Document document, TextSpan span, ProviderKey key)
    {
        var result = await Runner().RunRefactoringAsync(document, span, key, new ActionSelector(Title: NoMatchTitle), CancellationToken.None);
        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.SelectorNoMatch));
        return result.Offers;
    }

    private static void LogOffers(string label, IReadOnlyList<ActionOffer> offers)
        => TestContext.Out.WriteLine($"{label} offered titles: {string.Join(" | ", offers.Select(o => o.Title))}");

    private static Document DocumentAt(Solution solution, string path)
        => solution.GetDocument(solution.GetDocumentIdsWithFilePath(path).First())!;

    private static async Task<string> TextOfAsync(Document document) => (await document.GetTextAsync()).ToString();

    private static TextSpan CaretAt(string text, string marker) => new(text.IndexOf(marker, StringComparison.Ordinal), 0);

    private static bool IsUnder(string path, string folder)
        => Path.IsPathRooted(path) && path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // Applies the change set onto the committed solution through every document that carries each changed path.
    private static Solution ApplyChanges(Solution solution, DocumentChangeSet changes)
    {
        foreach (var (path, text) in changes)
        {
            foreach (var id in solution.GetDocumentIdsWithFilePath(path.Absolute))
            {
                solution = solution.WithDocumentText(id, SourceText.From(text));
            }
        }

        return solution;
    }

    private static async Task AssertNoCompileErrorsAsync(Solution solution)
    {
        foreach (var project in solution.Projects)
        {
            var compilation = await project.GetCompilationAsync(CancellationToken.None);
            var errors = compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            Assert.That(errors, Is.Empty, $"project {project.Name}");
        }
    }

    private static void WriteFixture(string root)
    {
        Write(root, "Fx.slnx", """
            <Solution>
              <Project Path="Lib/Lib.csproj" />
              <Project Path="App/App.csproj" />
            </Solution>
            """);

        Write(root, "Lib/Lib.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net10.0;netstandard2.0</TargetFrameworks>
                <LangVersion>latest</LangVersion>
                <ImplicitUsings>disable</ImplicitUsings>
              </PropertyGroup>
            </Project>
            """);

        Write(root, "App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <LangVersion>latest</LangVersion>
                <ImplicitUsings>disable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="../Lib/Lib.csproj" />
                <Compile Include="../Shared/Linked.cs" Link="Linked.cs" />
              </ItemGroup>
            </Project>
            """);

        // Linked into App from outside both project folders.
        Write(root, "Shared/Linked.cs", """
            namespace Shared
            {
                internal class LinkedThing
                {
                    internal int Twice(int v)
                    {
                        int linkedTemp = v * 2;
                        return linkedTemp;
                    }
                }
            }
            """);

        Write(root, "Lib/Calc.cs", """
            namespace Lib
            {
                public class Calc
                {
                    public int Add(int a, int b)
                    {
                        int temp = a + b;
                        return temp;
                    }
                }
            }
            """);

        // Class name does not match the file name.
        Write(root, "Lib/Mismatch.cs", """
            namespace Lib
            {
                public class Other
                {
                    public void Go() { }
                }
            }
            """);

        // Class name does not match the file name. App is single-target, so the rename is a typed change.
        Write(root, "App/Mismatch.cs", """
            namespace App
            {
                public class Other
                {
                    public void Go() { }
                }
            }
            """);

        // Namespace names a folder that is not this one.
        Write(root, "App/Sub/Mov.cs", """
            namespace App.Elsewhere
            {
                public class Mov
                {
                }
            }
            """);

        Write(root, "App/Use.cs", """
            namespace App
            {
                public class Use
                {
                    public int Run() { return new Lib.Calc().Add(1, 2); }
                }
            }
            """);
    }

    private static void Write(string root, string relativePath, string text)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void RestorePackages(string solutionPath, string workingDirectory)
    {
        // The binlog lives under the scratch root (never in the repo) and is deleted after a successful restore, so only failures leave one.
        var binlogPath = Path.Combine(ScratchRoot.Resolve(), "RestoreBinlogs", "restore_" + Guid.NewGuid().ToString("N") + ".binlog");
        Directory.CreateDirectory(Path.GetDirectoryName(binlogPath)!);

        // MSBuildLocator.RegisterDefaults() in this test process pins MSBuild toolset variables; the restore child must resolve its own (null removes the variable).
        var environment = new Dictionary<string, string?>();
        BuildIsolation.RemoveInheritedMsBuildPins(environment);
        environment["MSBUILDDISABLENODEREUSE"] = "1";
        environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

        // A leaked MSBuild worker node (nodeReuse) keeps the redirected pipes open after restore exits, so stop it from being spawned.
        var request = new RoslynSentinel.Common.ChildProcess.ChildProcessRequest(
            "dotnet",
            ["restore", solutionPath, "-nodeReuse:false", "--disable-build-servers", "-bl:" + binlogPath],
            TimeSpan.FromMinutes(5),
            workingDirectory,
            environment);

        // Waits for the root process to exit, not for pipe EOF, so a grandchild holding the pipes cannot stall the fixture; stdin is closed by the runner.
        var result = RoslynSentinel.Common.ChildProcess.ChildProcessCapture
            .RunAsync(request, System.Threading.CancellationToken.None)
            .GetAwaiter().GetResult();

        var output = result.StdOut + result.StdErr;
        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var start = Math.Max(0, lines.Length - 40);
        var tail = string.Join(Environment.NewLine, lines, start, lines.Length - start);

        if (result.TimedOut)
        {
            throw new InvalidOperationException(
                $"RoslynFeatureWriteEndToEndTests 'dotnet restore' for '{solutionPath}' did not finish within 5 minutes (RootExited={result.RootExited}, ExitCode={result.ExitCode?.ToString() ?? "none"}, DrainTimedOut={result.DrainTimedOut}, binlog '{binlogPath}'). Last 40 lines of output:{Environment.NewLine}{tail}");
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"RoslynFeatureWriteEndToEndTests 'dotnet restore' for '{solutionPath}' exited with code {result.ExitCode} (DrainTimedOut={result.DrainTimedOut}, binlog '{binlogPath}'). Last 40 lines of output:{Environment.NewLine}{tail}");
        }

        TryDeleteFile(binlogPath);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leaked scratch binlog is not a test failure.
        }
    }
}
