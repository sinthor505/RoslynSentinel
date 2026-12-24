using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("Ratchet")]
public sealed class LayerOperationScanTests
{
    [Test]
    public void Operations_ListPublicDeclaredMethodsOfEngineAndServiceClasses()
    {
        IReadOnlyList<OperationMethod> operations = LayerOperationScan.Operations(new[]
        {
            typeof(SyntheticEngine),
            typeof(DerivedEngine),
            typeof(SyntheticService),
            typeof(SyntheticHelper),
            typeof(HiddenEngine),
        });

        var names = operations.Select(o => o.TypeName + "." + o.MethodName).ToList();
        Assert.That(names, Is.EquivalentTo(new[]
        {
            "SyntheticEngine.PublicMethod",
            "SyntheticEngine.StaticMethod",
            "DerivedEngine.DerivedMethod",
            "SyntheticService.ServiceMethod",
        }));
    }

    [Test]
    public void ProjectNames_Engine_ListsGitAndEngineProjectsOnly()
    {
        string root = RepoRootLocator.Find(AppContext.BaseDirectory);

        IReadOnlyList<string> names = LayerOperationScan.ProjectNames(root, ResultLayer.Engine);

        Assert.That(names, Does.Contain("RoslynSentinel.Git"));
        Assert.That(names, Does.Contain("RoslynSentinel.Engines.Core"));
        Assert.That(names.Where(n => n != "RoslynSentinel.Git" && !n.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)), Is.Empty);
        Assert.That(names.Where(n => n.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public void ProjectNames_Service_ListsServiceProjectsOnly()
    {
        string root = RepoRootLocator.Find(AppContext.BaseDirectory);

        IReadOnlyList<string> names = LayerOperationScan.ProjectNames(root, ResultLayer.Service);

        Assert.That(names, Is.Not.Empty);
        Assert.That(names.Where(n => !n.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal)), Is.Empty);
        Assert.That(names.Where(n => n.StartsWith("RoslynSentinel.Tests", StringComparison.Ordinal)), Is.Empty);
    }

    public class SyntheticEngine
    {
        public void PublicMethod()
        {
        }

        public static void StaticMethod()
        {
        }

        public int Property { get; set; }

        public static SyntheticEngine operator +(SyntheticEngine left, SyntheticEngine right) => left;

        private void PrivateMethod()
        {
        }

        public override string ToString() => "synthetic";
    }

    public class DerivedEngine : SyntheticEngine
    {
        public void DerivedMethod()
        {
        }
    }

    public class SyntheticService
    {
        public void ServiceMethod()
        {
        }
    }

    public class SyntheticHelper
    {
        public void HelperMethod()
        {
        }
    }

    internal class HiddenEngine
    {
        public void HiddenMethod()
        {
        }
    }
}
