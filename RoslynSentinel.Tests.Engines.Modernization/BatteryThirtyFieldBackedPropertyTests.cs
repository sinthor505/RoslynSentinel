// Battery 30 regression tests for Bug 4: use_field_backed_properties -> semantically inverted
// (expanded instead of collapsed) + handler threw on empty result instead of returning gracefully.
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Modernization;
[TestFixture]
[Category("Battery30")]
public class BatteryThirtyFieldBackedPropertyTests
{
    private FakeWorkspaceManager _ws = null!;
    private SyntaxUpgradeEngine _suEngine = null!;
    [SetUp]
    public void Setup()
    {
        _ws = FakeWorkspaceManager.ReadWrite();
        _suEngine = TestEngines.SyntaxUpgradeEngine(_ws, TestEngines.SentinelConfiguration());
    }

    [TearDown]
    public void TearDown()
    {
        _ws?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _ws.SetTestSolution(solution);
    }

    // =========================================================================
    // Bug 4: use_field_backed_properties -> inverted direction + empty-string crash
    // =========================================================================
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_MissingFile_ThrowsNotFound()
    {
        // File not in workspace must surface as a typed NotFound, not a result string.
        SetSource("public class Dummy {}", "Dummy.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _suEngine.UseFieldBackedPropertiesAsync("NonExistentFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_WhenNoBackingFieldPairs_ThrowsNotFound()
    {
        // No pairs is nothing to do: the engine throws NotFound rather than returning the source.
        const string code = @"
public class Simple {
    public string Name { get; set; }
    public int Value { get; set; }
}";
        SetSource(code, "Simple.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _suEngine.UseFieldBackedPropertiesAsync("Simple.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_WhenBackingFieldPairExists_ConvertsToAutoProperty()
    {
        // Regression test for Bug 4: tool must collapse backing-field+property to auto-property.
        const string code = @"
public class Entity {
    private string _name;
    private int _count;
    public string Name { get => _name; set => _name = value; }
    public int Count   { get => _count; set => _count = value; }
}";
        SetSource(code, "Entity.cs");
        var result = await _suEngine.UseFieldBackedPropertiesAsync("Entity.cs");
        // Backing fields must be removed
        Assert.That(result.UpdatedText, Does.Not.Contain("private string _name"), "Backing field _name must be removed");
        Assert.That(result.UpdatedText, Does.Not.Contain("private int _count"), "Backing field _count must be removed");
        // Properties must become auto-properties
        Assert.That(result.UpdatedText, Contains.Substring("{ get; set; }"), "Properties must become auto-properties");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_WhenBackingFieldHasInitializer_TransfersInitializerToAutoProp()
    {
        const string code = @"
public class Settings {
    private string _host = ""localhost"";
    public string Host { get => _host; set => _host = value; }
}";
        SetSource(code, "Settings.cs");
        var result = await _suEngine.UseFieldBackedPropertiesAsync("Settings.cs");
        Assert.That(result.UpdatedText, Does.Not.Contain("private string _host"), "Backing field must be removed");
        Assert.That(result.UpdatedText, Contains.Substring("localhost"), "Initializer must be transferred to auto-property");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_WhenInitAccessorUsed_PreservesInitOnAutoProperty()
    {
        const string code = @"
public class Dto {
    private string _id;
    public string Id { get => _id; init => _id = value; }
}";
        SetSource(code, "Dto.cs");
        var result = await _suEngine.UseFieldBackedPropertiesAsync("Dto.cs");
        Assert.That(result.UpdatedText, Does.Not.Contain("private string _id"), "Backing field must be removed");
        // Should preserve init semantics
        Assert.That(result.UpdatedText, Contains.Substring("init"), "init accessor must be preserved");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_DoesNotExpandAutoPropertiesToBackingFields()
    {
        // Regression test ensuring the direction is correct: the tool must NOT expand auto-props.
        // With only auto-properties there is nothing to collapse, so the engine throws NotFound and expands nothing.
        const string code = @"
public class Auto {
    public string Name  { get; set; }
    public int    Count { get; set; }
}";
        SetSource(code, "Auto.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _suEngine.UseFieldBackedPropertiesAsync("Auto.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_ReadOnlyBackingField_ThrowsNotFound()
    {
        // readonly backing fields are not candidates, so there are no pairs to collapse and the engine throws NotFound
        const string code = @"
public class Immutable {
    private readonly string _id;
    public string Id { get => _id; }
    public Immutable(string id) { _id = id; }
}";
        SetSource(code, "Immutable.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _suEngine.UseFieldBackedPropertiesAsync("Immutable.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_StaticBackingField_ThrowsNotFound()
    {
        // static backing fields are not candidates, so there are no pairs to collapse and the engine throws NotFound
        const string code = @"
public class Registry {
    private static string _instance;
    public static string Instance { get => _instance; set => _instance = value; }
}";
        SetSource(code, "Registry.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _suEngine.UseFieldBackedPropertiesAsync("Registry.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
