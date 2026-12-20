using System.Text;

using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

/// <summary>
/// An NUnit test project and its solution generated in a temp directory (never inside the repo), restored from the NuGet cache the
/// repo's own test projects already fill. The caller passes the test source. Dispose deletes the directory.
/// </summary>
// DTO-EXEMPT: test helper that owns a temp directory, not a data carrier.
internal sealed class GeneratedNUnitProject : IDisposable
{
    private GeneratedNUnitProject(string directory, string projectName)
    {
        DirectoryPath = directory;
        ProjectName = projectName;
    }

    public string DirectoryPath { get; }

    public string ProjectName { get; }

    public string ProjectPath => Path.Combine(DirectoryPath, ProjectName, ProjectName + ".csproj");

    public string SolutionPath => Path.Combine(DirectoryPath, ProjectName + ".sln");

    /// <summary>Writes the project, the test source and the solution, then restores. <paramref name="testSource"/> is one C# file.</summary>
    public static async Task<GeneratedNUnitProject> CreateAsync(string projectName, string testSource, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(Path.GetTempPath(), "RoslynSentinelGenerated_" + Guid.NewGuid().ToString("N"));
        var project = new GeneratedNUnitProject(directory, projectName);
        Directory.CreateDirectory(Path.Combine(directory, projectName));

        await File.WriteAllTextAsync(project.ProjectPath, ProjectFile, Encoding.UTF8, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(directory, projectName, "GeneratedTests.cs"), testSource, Encoding.UTF8, cancellationToken);
        await File.WriteAllTextAsync(project.SolutionPath, SolutionFile(projectName), Encoding.UTF8, cancellationToken);

        await project.RunDotnetCheckedAsync(["restore", project.SolutionPath, "-nodeReuse:false", "--disable-build-servers"], cancellationToken);
        return project;
    }

    public Task BuildAsync(CancellationToken cancellationToken)
    {
        return RunDotnetCheckedAsync(["build", SolutionPath, "--no-restore", "-nodeReuse:false", "--disable-build-servers"], cancellationToken);
    }

    /// <summary>
    /// Runs `dotnet` in the project's directory without the MSBuildLocator pins of this process and without leaving an MSBuild node
    /// behind. A non-zero exit code is returned, not thrown. <paramref name="extraEnvironment"/> is applied last.
    /// </summary>
    public async Task<ChildProcessCaptureResult> RunDotnetAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? extraEnvironment = null)
    {
        var environment = new Dictionary<string, string?>();
        MsBuildPins.RemoveInheritedMsBuildPins(environment);
        environment["MSBUILDDISABLENODEREUSE"] = "1";
        environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        if (extraEnvironment is not null)
        {
            foreach (var (name, value) in extraEnvironment)
            {
                environment[name] = value;
            }
        }

        var request = new ChildProcessRequest("dotnet", arguments, TimeSpan.FromMinutes(5), DirectoryPath, environment);
        var capture = await ChildProcessCapture.RunAsync(request, cancellationToken);
        return capture.ThrowIfTimedOut("dotnet " + string.Join(' ', arguments));
    }

    // A dotnet/MSBuild worker node can hold a handle in the directory for a moment after its parent exits; a leaked temp folder is not a test failure.
    public void Dispose()
    {
        for (var attempt = 1; attempt <= 8; attempt++)
        {
            try
            {
                if (Directory.Exists(DirectoryPath))
                {
                    Directory.Delete(DirectoryPath, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    private async Task RunDotnetCheckedAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var capture = await RunDotnetAsync(arguments, cancellationToken);
        if (capture.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"'dotnet {arguments[0]}' for the generated project '{ProjectName}' ended with exit code {capture.ExitCode?.ToString() ?? "none"}. Output:{Environment.NewLine}{capture.StdOut}{capture.StdErr}");
        }
    }

    private const string ProjectFile = """
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <IsPackable>false</IsPackable>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.12.0" />
            <PackageReference Include="NUnit" Version="5.0.0" />
            <PackageReference Include="NUnit3TestAdapter" Version="6.4.0" />
          </ItemGroup>

        </Project>
        """;

    private static string SolutionFile(string projectName)
    {
        return $$"""
            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 18
            VisualStudioVersion = 18.9.12105.275
            MinimumVisualStudioVersion = 10.0.40219.1
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "{{projectName}}", "{{projectName}}\{{projectName}}.csproj", "{C4444444-4444-4444-4444-444444444444}"
            EndProject
            Global
            	GlobalSection(SolutionConfigurationPlatforms) = preSolution
            		Debug|Any CPU = Debug|Any CPU
            	EndGlobalSection
            	GlobalSection(ProjectConfigurationPlatforms) = postSolution
            		{C4444444-4444-4444-4444-444444444444}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
            		{C4444444-4444-4444-4444-444444444444}.Debug|Any CPU.Build.0 = Debug|Any CPU
            	EndGlobalSection
            EndGlobal
            """;
    }
}
