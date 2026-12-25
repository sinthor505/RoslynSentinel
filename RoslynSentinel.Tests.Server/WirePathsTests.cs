using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable]
// writes WireShapeOptions.ShapeSetting through Configure (FetchCall_UsesWirePath); the static setting is process-wide
public sealed class WirePathsTests
{
    [TearDown]
    public void TearDown()
    {
        WireShapeOptions.Configure([]);
    }

    [TestCase("successData", "data")]
    [TestCase("successData.items", "data.items")]
    [TestCase("successData[0]", "data[0]")]
    [TestCase("errorData.message", "message")]
    [TestCase("errorData.detail", "detail")]
    [TestCase("errorData.structuredDetail", "structuredDetail")]
    [TestCase("successData.items,errorData.message", "data.items,message")]
    [TestCase("successDataExtra", "successDataExtra")]
    public void Mapping_RoundTrips(string internalPath, string wirePath)
    {
        Assert.That(WirePaths.ToWire(internalPath, WireShapeKind.SingleData), Is.EqualTo(wirePath));
        Assert.That(WirePaths.ToInternal(wirePath, WireShapeKind.SingleData), Is.EqualTo(internalPath));

        Assert.That(WirePaths.ToWire(internalPath, WireShapeKind.Default), Is.EqualTo(internalPath));
        Assert.That(WirePaths.ToInternal(wirePath, WireShapeKind.Default), Is.EqualTo(wirePath));
    }

    [Test]
    public void FetchCall_UsesWirePath()
    {
        WireShapeOptions.Configure(["--wire-shape=single-data"]);
        string shaped = LargeResultHints.FetchCall("abc", path: "successData.items");
        Assert.That(shaped, Does.Contain("data.items"));
        Assert.That(shaped, Does.Not.Contain("successData.items"));

        WireShapeOptions.Configure([]);
        string defaultShape = LargeResultHints.FetchCall("abc", path: "successData.items");
        Assert.That(defaultShape, Does.Contain("successData.items"));
    }
}
