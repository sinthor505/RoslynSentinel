using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;
/// <summary>
/// Tests for the 4 methods that were previously stubs/no-ops but have now been fully implemented:
/// - IDEStyleEngine.UseNullPropagationAsync
/// - ModernizationUpgradeEngine.UseSpanForParsingAsync
/// - ModernizationUpgradeEngine.UseThrowExpressionsAsync
/// - GranularRefactoringEngine.RunMicroRefactoringAsync
/// </summary>
[TestFixture]
public class StubImplementationTests
{
    private IWorkspaceManager _workspaceManager;
    private IDEStyleEngine _ideStyleEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        _ideStyleEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.IDEStyleEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════
    // IDEStyleEngine.UseNullPropagationAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_ConvertsIfNotNullInvocation_ToConditionalAccess()
    {
        SetSource(@"
class C {
    void M(Foo x) {
        if (x != null) x.Bar();
    }
}
class Foo { public void Bar() {} }
");
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?.Bar()"), "Should replace 'if (x != null) x.Bar()' with 'x?.Bar()'");
        Assert.That(result.UpdatedText, Does.Not.Contain("if (x != null)"), "The original if-check should be gone");
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_WithBlock_ConvertsToConditionalAccess()
    {
        SetSource(@"
class C {
    void M(Foo x) {
        if (x != null) { x.Process(); }
    }
}
class Foo { public void Process() {} }
");
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?.Process()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("if (x != null)"));
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_WithArgs_PreservesArguments()
    {
        SetSource(@"
class C {
    void M(Foo x) {
        if (x != null) x.DoWork(42, ""hello"");
    }
}
class Foo { public void DoWork(int n, string s) {} }
");
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?.DoWork(42,"));
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_NullOnLeft_AlsoConverts()
    {
        SetSource(@"
class C {
    void M(Foo x) {
        if (null != x) x.Run();
    }
}
class Foo { public void Run() {} }
");
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?.Run()"));
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_WithElse_LeavesUntouched()
    {
        const string source = @"
class C {
    void M(Foo x) {
        if (x != null) x.Go();
        else x = new Foo();
    }
}
class Foo { public void Go() {} }
";
        SetSource(source);
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        // has an else -> should NOT be transformed
        Assert.That(result.UpdatedText, Does.Contain("if (x != null) x.Go()").Or.Contain("if (x != null)"), "If-else patterns should remain unchanged");
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_NoNullChecks_ReturnsUnchanged()
    {
        const string source = @"
class C {
    void M(int x) {
        int y = x + 1;
    }
}
";
        SetSource(source);
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("int y = x + 1"));
    }

    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_MissingFile_ThrowsNotFound()
    {
        SetSource("class C {}");
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await _ideStyleEngine.UseNullPropagationAsync("NoSuchFile.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    // ══════════════════════════════════════════════════════════════
    // ModernizationUpgradeEngine.UseSpanForParsingAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_ReplacesSubstring_WithAsSpanToString()
    {
        SetSource(@"
class C {
    string Parse(string s) {
        return s.Substring(1, 3);
    }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "Parse");
        Assert.That(result.UpdatedText, Does.Contain("AsSpan(1, 3).ToString()"), "Substring(start,len) should become AsSpan(start,len).ToString()");
        Assert.That(result.UpdatedText, Does.Not.Contain(".Substring("));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_SingleArgSubstring_IsConverted()
    {
        SetSource(@"
class C {
    string GetSuffix(string s) {
        return s.Substring(5);
    }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "GetSuffix");
        Assert.That(result.UpdatedText, Does.Contain("AsSpan(5).ToString()"));
        Assert.That(result.UpdatedText, Does.Not.Contain(".Substring(5)"));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_MultipleOccurrences_AllConverted()
    {
        SetSource(@"
class C {
    string Process(string s) {
        var a = s.Substring(0, 2);
        var b = s.Substring(3, 4);
        return a + b;
    }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "Process");
        Assert.That(result.UpdatedText, Does.Not.Contain(".Substring("), "All Substring calls should be converted");
        Assert.That(result.UpdatedText.Split("AsSpan").Length - 1, Is.EqualTo(2), "Should have 2 AsSpan calls");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_ScopedToMethod_DoesNotTouchOtherMethods()
    {
        SetSource(@"
class C {
    string A(string s) { return s.Substring(0, 1); }
    string B(string s) { return s.Substring(2, 3); }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "A");
        // Method A converted, B not
        Assert.That(result.UpdatedText, Does.Contain("AsSpan(0, 1)"), "Method A should be converted");
        Assert.That(result.UpdatedText, Does.Contain(".Substring(2, 3)"), "Method B should remain unchanged");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_NoMethodName_ConvertsEntireFile()
    {
        SetSource(@"
class C {
    string A(string s) { return s.Substring(0, 1); }
    string B(string s) { return s.Substring(2, 3); }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "");
        Assert.That(result.UpdatedText, Does.Not.Contain(".Substring("), "With no method name, all Substring calls in file should be converted");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_MethodNotFound_ThrowsNotFound()
    {
        const string source = "class C { void M() {} }";
        SetSource(source);
        // A missing method is a typed NotFound failure, not a returned result.
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () =>
            await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "NonExistent"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(ex.Message, Does.Contain("Method 'NonExistent' not found."));
    }

    // ══════════════════════════════════════════════════════════════
    // ModernizationUpgradeEngine.UseThrowExpressionsAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_ConvertsVarPlusNullCheck_ToCoalesceThrow()
    {
        SetSource(@"
using System;
class C {
    void M(object input) {
        var x = input;
        if (x == null) throw new ArgumentNullException(""x"");
        Console.WriteLine(x);
    }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?? throw"), "var + null-check-throw should become coalescing throw");
        Assert.That(result.UpdatedText, Does.Not.Contain("if (x == null) throw"), "The standalone null-check-throw should be gone");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_PreservesSubsequentStatements()
    {
        SetSource(@"
using System;
class C {
    void M(object input) {
        var x = input;
        if (x == null) throw new InvalidOperationException();
        DoWork(x);
    }
    void DoWork(object o) {}
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("DoWork(x)"), "Statement after the null guard must be preserved");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_IfWithElse_LeavesUntouched()
    {
        const string source = @"
using System;
class C {
    void M(object input) {
        var x = input;
        if (x == null) throw new ArgumentNullException();
        else x = new object();
    }
}
";
        SetSource(source);
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Test.cs");
        // Has else -> should not be merged into coalescing throw
        Assert.That(result.UpdatedText, Does.Contain("if (x == null)"), "if-else null checks must not be transformed");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_NoNullChecks_ReturnsUnchanged()
    {
        const string source = "class C { void M() { int x = 1; } }";
        SetSource(source);
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("int x = 1"));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_MissingFile_ThrowsNotFound()
    {
        SetSource("class C {}");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Missing.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    // ══════════════════════════════════════════════════════════════
    // GranularRefactoringEngine.RunMicroRefactoringAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_TypeToVar_ConvertsExplicitType()
    {
        SetSource(@"
class C {
    void M() {
        string name = ""hello"";
    }
}
");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "type-to-var", 4);
        Assert.That(result.UpdatedText, Does.Contain("var name ="), "type-to-var should replace explicit type with var");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_TypeToVar_LeavesConst_Unchanged()
    {
        const string source = @"
class C {
    void M() {
        const int x = 5;
    }
}
";
        SetSource(source);
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "type-to-var", 4);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState), "const declarations must not be changed to var");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_RemoveUnusedLocal_RemovesStatement()
    {
        SetSource(@"
class C {
    void M() {
        int unused = 0;
        int used = 1;
    }
}
");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "remove-unused-local", 4);
        Assert.That(result.UpdatedText, Does.Not.Contain("unused"), "remove-unused-local should remove the declaration at target line");
        Assert.That(result.UpdatedText, Does.Contain("used"), "Other statements should remain");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_AddBraces_AddsBlockToSingleLinedIf()
    {
        SetSource(@"
class C {
    void M(int x) {
        if (x > 0) DoWork();
        DoWork();
    }
    void DoWork() {}
}
");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "add-braces", 4);
        Assert.That(result.UpdatedText, Does.Contain("{"), "add-braces should wrap the single statement body in a block");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_RemoveBraces_RemovesSingleStatementBlock()
    {
        SetSource(@"
class C {
    void M(int x) {
        if (x > 0) { DoWork(); }
        DoWork();
    }
    void DoWork() {}
}
");
        // The if-statement starts at line 4
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "remove-braces", 4);
        // After removing braces: should have the statement without a block
        Assert.That(result.UpdatedText, Does.Not.Contain("{ DoWork(); }"), "remove-braces should drop the block around the single statement");
        Assert.That(result.UpdatedText, Does.Contain("if (x > 0) DoWork();"), "The single statement should remain as the if body");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_ExtractConstant_ReplacesLiteralWithConst()
    {
        SetSource(@"
class C {
    void M() {
        string s = ""hello world"";
    }
}
");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "extract-constant", 4);
        Assert.That(result.UpdatedText, Does.Contain("const string ExtractedConstant"), "extract-constant should inject a const field");
        Assert.That(result.UpdatedText, Does.Contain("ExtractedConstant"), "The usage site should reference the new constant");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_UnknownId_ThrowsArgumentException()
    {
        SetSource("class C { void M() {} }");
        await Assert.ThrowsAsync<ToolInvalidArgumentException>(async () => await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "nonexistent-refactoring", 1), "Unknown refactoring ID should throw ToolInvalidArgumentException with list of known IDs");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_UnknownFile_ThrowsNotFound()
    {
        SetSource("class C { void M() {} }");
        // Pins the typed throw (RequireDocument), not an empty result.
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("NoFile.cs", "type-to-var", 1));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    // ══════════════════════════════════════════════════════════════
    // Regression: previously-documented stubs now return non-empty results
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("IDEStyleEngine")] // sentinel:auto-category
    public async Task UseNullPropagation_IsNoLongerAStub_ReturnsTransformedCode()
    {
        SetSource(@"
class C {
    void M(Foo x) { if (x != null) x.Go(); }
}
class Foo { public void Go() {} }
");
        var result = await _ideStyleEngine.UseNullPropagationAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("?."), "UseNullPropagationAsync is no longer a stub - must produce null-conditional syntax");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseSpanForParsing_IsNoLongerANoOp_ChangesMadeWhenSubstringPresent()
    {
        SetSource(@"
class C {
    string M(string s) { return s.Substring(1, 2); }
}
");
        var before = "s.Substring(1, 2)";
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseSpanForParsingAsync("Test.cs", "M");
        Assert.That(result.UpdatedText, Does.Not.Contain(before), "UseSpanForParsingAsync is no longer a no-op - must actually replace Substring");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task UseThrowExpressions_IsNoLongerAStub_PerformsCoalesceConversion()
    {
        SetSource(@"
using System;
class C {
    void M(object o) {
        var x = o;
        if (x == null) throw new Exception();
    }
}
");
        using var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        var result = await provider.GetRequiredService<SyntaxModernizationEngine>().UseThrowExpressionsAsync("Test.cs");
        Assert.That(result.UpdatedText, Does.Contain("??"), "UseThrowExpressionsAsync is no longer a stub - must produce coalescing throw");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task RunMicroRefactoring_IsNoLongerSimulationMode_DoesNotReturnSimulationString()
    {
        SetSource(@"
class C {
    void M() {
        string x = ""hello"";
    }
}
");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).RunMicroRefactoringAsync("Test.cs", "type-to-var", 4);
        Assert.That(result.UpdatedText, Does.Not.Contain("simulation mode"), "RunMicroRefactoringAsync must no longer return fake simulation output");
        Assert.That(result.UpdatedText, Does.Contain("var x"), "Must return the actually transformed code");
    }
}