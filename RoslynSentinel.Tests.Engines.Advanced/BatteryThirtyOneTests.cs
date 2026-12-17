// Battery #31 -> Regression tests for inline_class and convert_method_to_indexer
// Covers the two bugs fixed in this battery:
//   1. inline_class was an unimplemented stub (InvalidOperationException)
//   2. convert_method_to_indexer had silent no-op on method-not-found / wrong param count
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("StructuralRefactoringEngine")] // sentinel:auto-category
public class BatteryThirtyOneTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private BasicRefactoringEngine _refactoringEngine;
    private StructuralRefactoringEngine _advancedStructuralEngine;
    private MappingEngine _mappingEngine;
    private SemanticRefactoringEngine _semanticRefactoringEngine;
    private LogicSimplificationEngine _advancedLogicEngine;
    private StructuralRefinementEngine _structuralRefinementEngine;
    private CodeStyleEngine _codeStyleEngine;
    private LogicSimplificationEngine _codeFlowEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private LogicSimplificationEngine _logicOptimizationEngine;
    private SyntaxModernizationEngine _modernizationEngine;
    private ValidationEngine _validationEngine;
    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _refactoringEngine = Support.Basic.TestEngines.BasicRefactoringEngine(_workspaceManager, NullLogger<BasicRefactoringEngine>.Instance, _config);
        _advancedStructuralEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);
        _mappingEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MappingEngine(_workspaceManager);
        _semanticRefactoringEngine = Support.Basic.TestEngines.SemanticRefactoringEngine(_workspaceManager);
        _advancedLogicEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        _structuralRefinementEngine = Support.Basic.TestEngines.StructuralRefinementEngine(_workspaceManager, _config);
        _codeStyleEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CodeStyleEngine(_workspaceManager, _config);
        _codeFlowEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        _advancedRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AdvancedRefactoringEngine(_workspaceManager);
        _logicOptimizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        _modernizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config);
        _validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager, Support.Basic.TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultiFile(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // ======================================================================
    // inline_class -> Bug Fix: Was throwing InvalidOperationException (stub)
    // ======================================================================
    [Test]
    public async Task InlineClass_SameFile_MovesPublicMembers()
    {
        const string src = @"
public class Helper { public int Value = 42; public void Go() {} }
public class Owner {}";
        SetSource(src, "SameFile.cs");
        var result = await _advancedStructuralEngine.InlineClassAsync("SameFile.cs", "SameFile.cs", "Helper");
        Assert.That(result, Does.ContainKey(new FilePathWrapper("SameFile.cs")), "Should produce updated file");
        var content = result["SameFile.cs"];
        Assert.That(content, Does.Contain("Value"), "Owner should contain the inlined field");
        Assert.That(content, Does.Contain("Go"), "Owner should contain the inlined method");
        Assert.That(content, Does.Not.Contain("class Helper"), "Helper class should be removed");
        Assert.That(content, Does.Contain("class Owner"), "Owner class should remain");
    }

    [Test]
    public async Task InlineClass_SameFile_ReturnsDictionaryNotThrow()
    {
        // Regression: was throwing InvalidOperationException as a stub
        const string src = @"
public class HelperClass { public string Tag = ""hello""; }
public class Consumer {}";
        SetSource(src, "File.cs");
        // Must not throw
        Dictionary<FilePathWrapper, string>? result = null;
        await Assert.DoesNotThrowAsync(async () =>
        {
            var rawResult = await _advancedStructuralEngine.InlineClassAsync("File.cs", "File.cs", "HelperClass");
            result = rawResult;
        });
        Assert.That(result, Does.ContainKey(new FilePathWrapper("File.cs")), "Should produce updated File.cs");
        Assert.That(result!["File.cs"], Does.Not.Contain("class HelperClass"), "HelperClass should be inlined and removed");
    }

    [Test]
    public async Task InlineClass_SameFile_MultipleMembers_AllMoved()
    {
        const string src = @"
public class DataClass {
    public int Alpha;
    public string Beta = """";
    public void Gamma() {}
    public int Delta() => 1;
}
public class Target {}";
        SetSource(src, "Multi.cs");
        var result = await _advancedStructuralEngine.InlineClassAsync("Multi.cs", "Multi.cs", "DataClass");
        var content = result["Multi.cs"];
        Assert.That(content, Does.Contain("Alpha"));
        Assert.That(content, Does.Contain("Beta"));
        Assert.That(content, Does.Contain("Gamma"));
        Assert.That(content, Does.Contain("Delta"));
        Assert.That(content, Does.Not.Contain("class DataClass"));
    }

    [Test]
    public async Task InlineClass_CrossFile_MovesMembers()
    {
        SetMultiFile(("Source.cs", "namespace App; public class Helper { public int Value; public void Act() {} }"), ("Target.cs", "namespace App; public class Owner {}"));
        var result = await _advancedStructuralEngine.InlineClassAsync("Source.cs", "Target.cs", "Helper");
        Assert.That(result, Does.ContainKey(new FilePathWrapper("Target.cs")), "Target file should be updated");
        var targetContent = result["Target.cs"];
        Assert.That(targetContent, Does.Contain("Value"), "Value field should be in target");
        Assert.That(targetContent, Does.Contain("Act"), "Act method should be in target");
    }

    [Test]
    public async Task InlineClass_CrossFile_SourceClassRemoved()
    {
        SetMultiFile(("Source.cs", "namespace App; public class Helper { public int X; }"), ("Target.cs", "namespace App; public class Owner {}"));
        var result = await _advancedStructuralEngine.InlineClassAsync("Source.cs", "Target.cs", "Helper");
        Assert.That(result, Does.ContainKey(new FilePathWrapper("Source.cs")), "Source file should also be returned");
        var sourceContent = result["Source.cs"];
        Assert.That(sourceContent, Does.Not.Contain("class Helper"), "Helper should be removed from source");
    }

    [Test]
    public async Task InlineClass_ClassNotFound_ThrowsNotFound()
    {
        const string src = "public class Existing {}";
        SetSource(src, "File.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _advancedStructuralEngine.InlineClassAsync("File.cs", "File.cs", "NonExistent"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("NonExistent"), "Exception message should mention the missing class");
    }

    [Test]
    public async Task InlineClass_SourceFileNotFound_ThrowsNotFound()
    {
        SetSource("public class Existing {}", "File.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _advancedStructuralEngine.InlineClassAsync("doesnotexist.cs", "File.cs", "Anything"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InlineClass_TargetFileNotFound_ThrowsNotFound()
    {
        SetSource("public class Src {}", "Source.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _advancedStructuralEngine.InlineClassAsync("Source.cs", "doesnotexist.cs", "Src"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InlineClass_SameFile_NoOtherClass_ThrowsTargetIneligible()
    {
        const string src = "public class LoneClass { public int X; }";
        SetSource(src, "Lone.cs");
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await _advancedStructuralEngine.InlineClassAsync("Lone.cs", "Lone.cs", "LoneClass"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task InlineClass_EmptyClass_ProducesValidResult()
    {
        const string src = @"
public class Empty {}
public class Recipient { public int Existing; }";
        SetSource(src, "F.cs");
        var result = await _advancedStructuralEngine.InlineClassAsync("F.cs", "F.cs", "Empty");
        // Empty class inlined -> should succeed, Recipient should still exist, Empty removed
        Assert.That(result, Does.ContainKey(new FilePathWrapper("F.cs")));
        var updatedContent = result["F.cs"];
        Assert.That(updatedContent, Does.Contain("class Recipient"));
        Assert.That(updatedContent, Does.Not.Contain("class Empty"));
    }

    [Test]
    public async Task InlineClass_TwoTargetCandidates_NoName_IsAmbiguous()
    {
        SetMultiFile(("Source.cs", "namespace App; public class Helper { public int Value; }"), ("Target.cs", "namespace App;\npublic class Alpha {}\npublic class Beta {}\n"));
        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _advancedStructuralEngine.InlineClassAsync("Source.cs", "Target.cs", "Helper"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Any(c => c.Signature.Contains("Alpha")), Is.True, "Alpha is a typed candidate");
        Assert.That(ex.Candidates!.Any(c => c.Signature.Contains("Beta")), Is.True, "Beta is a typed candidate");
        // The engine returns the changes instead of writing them; the throw means no change set exists.
    }

    [Test]
    public async Task InlineClass_TargetClassName_MergesIntoThatClass()
    {
        SetMultiFile(("Source.cs", "namespace App; public class Helper { public int Value; }"), ("Target.cs", "namespace App;\npublic class Alpha {}\npublic class Beta {}\n"));
        var result = await _advancedStructuralEngine.InlineClassAsync("Source.cs", "Target.cs", "Helper", targetClassName: "Beta");
        var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(result["Target.cs"]).GetRoot();
        var classes = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().ToList();
        var beta = classes.Single(c => c.Identifier.Text == "Beta");
        var alpha = classes.Single(c => c.Identifier.Text == "Alpha");
        Assert.That(beta.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>().Any(f => f.Declaration.Variables.Any(v => v.Identifier.Text == "Value")), Is.True, "Value lands under Beta");
        Assert.That(alpha.Members, Is.Empty, "Alpha is untouched");
    }

    // ======================================================================
    // inline_class -> Cross-file type reference updates (⭐⭐⭐⭐⭐)
    // ======================================================================
    [Test]
    public async Task InlineClass_CrossFile_UpdatesTypeReferencesInThirdFile()
    {
        // A third file that holds a variable typed as 'Helper'. After inlining Helper into Owner,
        // that reference should be renamed to 'Owner' in the returned dictionary.
        SetMultiFile(("Helper.cs", "namespace App; public class Helper { public int Value; }"), ("Owner.cs", "namespace App; public class Owner {}"), ("Consumer.cs", "namespace App; public class Consumer { public Helper? Instance; }"));
        var result = await _advancedStructuralEngine.InlineClassAsync("Helper.cs", "Owner.cs", "Helper");
        // Primary files updated
        Assert.That(result, Does.ContainKey(new FilePathWrapper("Owner.cs")), "Target file should be in result");
        Assert.That(result["Owner.cs"], Does.Contain("Value"), "Owner should contain inlined member");
        // Third file should also be updated: 'Helper' -> 'Owner'
        Assert.That(result, Does.ContainKey(new FilePathWrapper("Consumer.cs")), "Third file with type reference should also be updated");
        Assert.That(result["Consumer.cs"], Does.Not.Contain("Helper"), "Old class name should be gone");
        Assert.That(result["Consumer.cs"], Does.Contain("Owner"), "New class name should appear");
    }

    // ======================================================================
    // convert_method_to_indexer -> Bug Fix: Silent no-op on error conditions
    // ======================================================================
    [Test]
    public async Task ConvertMethodToIndexer_MethodNotFound_ThrowsNotFound()
    {
        const string src = "public class MyClass { public int Compute(int x) => x * 2; }";
        SetSource(src, "C.cs");
        // Regression: was silently returning original content with no indication of failure
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.NotFoundException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "NoSuchMethod"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("NoSuchMethod"), "the message should name the missing method");
    }

    [Test]
    public async Task ConvertMethodToIndexer_ZeroParams_ThrowsTargetIneligible()
    {
        const string src = "public class MyClass { public int GetValue() => 42; }";
        SetSource(src, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "GetValue"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.TargetIneligible), "Zero-param method cannot become indexer");
        Assert.That(ex.Message, Does.Contain("exactly one parameter"), "the message should give the parameter-count reason");
    }

    [Test]
    public async Task ConvertMethodToIndexer_TwoParams_ThrowsTargetIneligible()
    {
        const string src = "public class MyClass { public int Get(int row, int col) => row + col; }";
        SetSource(src, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "Get"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.TargetIneligible), "Two-param method cannot become indexer");
        Assert.That(ex.Message, Does.Contain("exactly one parameter (has 2)"), "the message should give the engine's specific reason");
    }

    [Test]
    public async Task ConvertMethodToIndexer_StaticMethod_ThrowsTargetIneligible()
    {
        const string src = "public class MyClass { public static int Get(int i) => i; }";
        SetSource(src, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "Get"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.TargetIneligible), "Static method cannot become indexer");
        Assert.That(ex.Message, Does.Contain("static indexers"), "the message should explain that C# has no static indexers");
    }

    [Test]
    public async Task ConvertMethodToIndexer_AbstractNoBody_ThrowsTargetIneligible()
    {
        const string src = "public abstract class Base { public abstract int Get(int i); }";
        SetSource(src, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "Get"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.TargetIneligible), "Abstract method with no body cannot become indexer");
        Assert.That(ex.Message, Does.Contain("has no body"), "the message should explain that the method has no body");
    }

    [Test]
    public async Task ConvertMethodToIndexer_BlockBody_CreatesIndexer()
    {
        const string src = @"
public class MyList {
    private int[] _data = new int[10];
    public int Get(int i) { return _data[i]; }
}";
        SetSource(src, "C.cs");
        var result = await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "Get");
        Assert.That(result.UpdatedText, Does.Not.StartWith("// ERROR:"), "Should succeed for valid block-body method");
        Assert.That(result.UpdatedText, Does.Contain("this[int i]"), "Should produce indexer syntax");
        Assert.That(result.UpdatedText, Does.Not.Contain("Get(int i)"), "Original method should be replaced");
    }

    [Test]
    public async Task ConvertMethodToIndexer_ExpressionBody_CreatesIndexer()
    {
        const string src = @"
public class MyList {
    private int[] _data = new int[10];
    public int Get(int index) => _data[index];
}";
        SetSource(src, "C.cs");
        var result = await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "Get");
        Assert.That(result.UpdatedText, Does.Not.StartWith("// ERROR:"), "Should succeed for expression-body method");
        Assert.That(result.UpdatedText, Does.Contain("this[int index]"), "Should produce indexer");
    }

    [Test]
    public async Task ConvertMethodToIndexer_MissingFile_ThrowsNotFound()
    {
        SetSource("public class X {}", "Known.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("unknown_file.cs", "Get"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ConvertMethodToIndexer_SuccessPreservesReturnType()
    {
        const string src = @"
public class Lookup {
    private string[] _items = new[] { ""a"", ""b"" };
    public string Item(int n) => _items[n];
}";
        SetSource(src, "Lookup.cs");
        var result = await _advancedStructuralEngine.ConvertMethodToIndexerAsync("Lookup.cs", "Item");
        Assert.That(result.UpdatedText, Does.Contain("string"), "Indexer should preserve string return type");
        Assert.That(result.UpdatedText, Does.Contain("this[int n]"), "Indexer should use original parameter name");
    }

    [Test]
    public async Task ConvertMethodToIndexer_ErrorPreservesOriginalContent_ThrowsNotFound()
    {
        // A not-found method throws before any rewrite, so the engine returns no source to corrupt
        const string src = "public class C { public int Compute(int x) => x; }";
        SetSource(src, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.NotFoundException>(async () => await _advancedStructuralEngine.ConvertMethodToIndexerAsync("C.cs", "NotAMethod"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("NotAMethod"), "the message should name the missing method");
    }
}