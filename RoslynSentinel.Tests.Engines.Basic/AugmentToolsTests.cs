using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Regression tests for Bug #11 (GenerateToStringSafe) and Bug #12 (ExtractMethodTool).
///
/// Bug #11 -> MS generate_tostring produces unescaped literal braces in the interpolated
/// string format section, e.g.:
///     $"AuthUser { Id = {Id}, Email = {Email} }"
/// The outer `{ Id =` is parsed as an interpolation hole -> CS8086 compiler error.
/// Fix: emit {{ and }} for literal braces:
///     $"AuthUser {{ Id = {Id}, Email = {Email} }}"
///
/// Bug #12 -> MS extract_method generates `private void MethodName(...)` when the
/// selected block ends with `return <expression>`, producing a compile error because
/// the extracted method has the wrong (void) return type.
/// Fix: use SemanticModel.GetTypeInfoTool() on the return expression.
/// </summary>
[TestFixture]
[Category("MsAugmentResult")] // sentinel:auto-category
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class AugmentToolsTests
{
    private IWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Bug #11 -> GenerateToStringSafe
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Bug #11 regression: generated output must use {{ and }} for literal braces")]
    public async Task GenerateToStringSafe_WithPublicProperties_EmitsEscapedBraces()
    {
        const string source = @"
public class AuthUser
{
    public Guid Id { get; set; }
    public string Email { get; set; }
    public bool IsActive { get; set; }
}";
        SetSource(source, "AuthUser.cs");

        var result = await _engine.GenerateToStringSafeAsync("AuthUser.cs", "AuthUser");

        Assert.That(!result.IsError, Is.True, result.Error);
        // CRITICAL: literal braces must be escaped as {{ and }}
        Assert.That(result.UpdatedContent, Does.Contain("{{ "),
            "Must use {{ for the literal opening brace (CS8086 regression)");
        Assert.That(result.UpdatedContent, Does.Contain(" }}"),
            "Must use }} for the literal closing brace (CS8086 regression)");
        // MemberTool interpolations must still be present (unescaped)
        Assert.That(result.UpdatedContent, Does.Contain("{Id}"),
            "Id interpolation must be present");
        Assert.That(result.UpdatedContent, Does.Contain("{Email}"),
            "Email interpolation must be present");
        Assert.That(result.UpdatedContent, Does.Contain("{IsActive}"),
            "IsActive interpolation must be present");
        // The correct escaped pattern must appear (NOT the single-brace MS bug pattern).
        // We check for the escaped form positively: "{{ Id =" -> double braces mean literal brace.
        Assert.That(result.UpdatedContent, Does.Contain("{{ Id ="),
            "Must use {{ (escaped) before member list - single { Id = triggers CS8086");
    }

    [Test]
    [Description("Generated code must compile without CS8086 or any other error")]
    public async Task GenerateToStringSafe_GeneratedCode_CompilesCleanly()
    {
        const string source = @"
public class MyModel
{
    public int Value { get; set; }
    public string Name { get; set; }
}";
        SetSource(source, "MyModel.cs");

        var result = await _engine.GenerateToStringSafeAsync("MyModel.cs", "MyModel");

        Assert.That(!result.IsError, Is.True, result.Error);

        // Verify the generated file compiles without errors
        // Must specify DynamicallyLinkedLibrary -> the file is a class, not a console app.
        var tree = CSharpSyntaxTree.ParseText(result.UpdatedContent!);
        var compilation = CSharpCompilation.Create("TestCompile",
            syntaxTrees: [tree],
            options: new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary),
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.That(errors, Is.Empty,
            $"Generated code must compile without errors:\n"
            + string.Join("\n", errors.Select(d => d.ToString())));
    }

    [Test]
    [Description("Explicit member list restricts which properties appear in ToString")]
    public async Task GenerateToStringSafe_WithExplicitMembers_OnlyIncludesSpecifiedMembers()
    {
        const string source = @"
public class User
{
    public Guid Id { get; set; }
    public string Name { get; set; }
    public string PasswordHash { get; set; }
}";
        SetSource(source, "User.cs");

        var result = await _engine.GenerateToStringSafeAsync(
            "User.cs", "User", ["Id", "Name"]);

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{Id}"),
            "Should include Id");
        Assert.That(result.UpdatedContent, Does.Contain("{Name}"),
            "Should include Name");
        Assert.That(result.UpdatedContent, Does.Not.Contain("{PasswordHash}"),
            "PasswordHash must not appear when not in explicit member list");
    }

    [Test]
    [Description("Public fields (not properties) must also be included by default")]
    public async Task GenerateToStringSafe_WithPublicField_IncludesFieldInOutput()
    {
        const string source = @"
public class Point
{
    public int X;
    public int Y;
}";
        SetSource(source, "Point.cs");

        var result = await _engine.GenerateToStringSafeAsync("Point.cs", "Point");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{X}"), "Should include field X");
        Assert.That(result.UpdatedContent, Does.Contain("{Y}"), "Should include field Y");
    }

    [Test]
    [Description("Static members must not be included in ToString")]
    public async Task GenerateToStringSafe_SkipsStaticMembers()
    {
        const string source = @"
public class Config
{
    public static int MaxRetry { get; set; }
    public string Name { get; set; }
}";
        SetSource(source, "Config.cs");

        var result = await _engine.GenerateToStringSafeAsync("Config.cs", "Config");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{Name}"),
            "Instance property Name should be included");
        Assert.That(result.UpdatedContent, Does.Not.Contain("{MaxRetry}"),
            "Static property MaxRetry should be excluded");
    }

    [Test]
    [Description("Missing type returns a Fail result with a descriptive message")]
    public async Task GenerateToStringSafe_TypeNotFound_ReturnsFail()
    {
        SetSource("public class Foo { public int X { get; set; } }", "Foo.cs");

        var result = await _engine.GenerateToStringSafeAsync("Foo.cs", "NonExistentType");

        Assert.That(!result.IsError, Is.False,
            "Should return Fail when the type does not exist");
        Assert.That(result.Error, Does.Contain("NonExistentType"),
            "ErrorData message should identify the missing type");
    }

    [Test]
    public async Task GenerateToStringSafe_TypeNotFound_KeepsFacts()
    {
        SetSource("public class Foo { public int X { get; set; } }", "Foo.cs");

        var result = await _engine.GenerateToStringSafeAsync("Foo.cs", "NonExistentType");

        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.Facts.OfType<DeclarationNotFoundHint>().Select(h => h.Key), Does.Contain(DeclarationNotFoundHintKey.NoSimilarName));
    }

    [Test]
    [Description("Calling the tool a second time when ToString() already exists returns Fail")]
    public async Task GenerateToStringSafe_ToStringAlreadyExists_ReturnsFail()
    {
        const string source = @"
public class Foo
{
    public int X { get; set; }
    public override string ToString() => $""Foo {X}"";
}";
        SetSource(source, "Foo.cs");

        var result = await _engine.GenerateToStringSafeAsync("Foo.cs", "Foo");

        Assert.That(!result.IsError, Is.False,
            "Should return Fail when ToString() is already present");
        Assert.That(result.Error, Does.Contain("already"),
            "ErrorData message should mention the conflict");
    }

    [Test]
    [Description("Type with no public members and no explicit list returns Fail")]
    public async Task GenerateToStringSafe_NoPublicMembers_ReturnsFail()
    {
        const string source = @"
public class InternalOnly
{
    private int _x;
    internal string _y;
}";
        SetSource(source, "InternalOnly.cs");

        var result = await _engine.GenerateToStringSafeAsync("InternalOnly.cs", "InternalOnly");

        Assert.That(!result.IsError, Is.False,
            "Should return Fail when there are no public members to include");
    }

    [Test]
    [Description("File not found throws ToolNotFoundException with ErrorCode NotFound")]
    public async Task GenerateToStringSafe_FileNotFound_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.GenerateToStringSafeAsync(
            @"C:\does\not\exist.cs", "SomeType"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("Record types with properties are supported just like classes")]
    public async Task GenerateToStringSafe_RecordType_Works()
    {
        const string source = @"
public record OrderItem
{
    public Guid ProductId { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}";
        SetSource(source, "OrderItem.cs");

        var result = await _engine.GenerateToStringSafeAsync("OrderItem.cs", "OrderItem");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{{ "),
            "Must use escaped braces even for record types");
        Assert.That(result.UpdatedContent, Does.Contain("{ProductId}"));
        Assert.That(result.UpdatedContent, Does.Contain("{Quantity}"));
        Assert.That(result.UpdatedContent, Does.Contain("{UnitPrice}"));
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Bug #12 -> ExtractMethodTool
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Bug #12 regression: return type must not be void when extracting 'return new T{}'")]
    public async Task ExtractMethod_ReturnNewObject_HasCorrectReturnType()
    {
        const string source = @"
public class Payload
{
    public int Value { get; set; }
}

public class Builder
{
    public Payload Build(int x)
    {
        if (x > 0)
        {
            return new Payload { Value = x };
        }
        return new Payload();
    }
}";
        SetSource(source, "Builder.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Builder.cs", "CreatePayload", "return new Payload { Value = x }");

        Assert.That(!result.IsError, Is.True, result.Error);
        // CRITICAL: must not be void (the MS bug)
        Assert.That(result.UpdatedContent, Does.Not.Contain("void CreatePayload("),
            "Must NOT generate void return type for a value-returning extraction (Bug #12)");
        // Must have the correct return type
        Assert.That(result.UpdatedContent, Does.Contain("Payload CreatePayload("),
            "Extracted method must have 'Payload' return type");
    }

    [Test]
    [Description("Extracting a void block should correctly produce void return type")]
    public async Task ExtractMethod_VoidBlock_HasVoidReturnType()
    {
        const string source = @"
public class Logger
{
    private string _log = string.Empty;

    public void Process(string msg)
    {
        var formatted = msg.Trim();
        _log += formatted;
    }
}";
        SetSource(source, "Logger.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Logger.cs", "AppendLog", "_log += formatted");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("void AppendLog("),
            "Void block extraction should produce void return type");
    }

    [Test]
    [Description("Extracting 'return value * 2' should produce int return type and include parameter")]
    public async Task ExtractMethod_ReturnArithmetic_HasCorrectReturnTypeAndParameter()
    {
        const string source = @"
public class Calc
{
    public int Double(int value)
    {
        return value * 2;
    }
}";
        SetSource(source, "Calc.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Calc.cs", "ComputeDouble", "return value * 2");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("int ComputeDouble("),
            "Should have int return type (not void)");
        // 'value' flows in from outside and must become a parameter
        Assert.That(result.UpdatedContent, Does.Contain("value"),
            "Should include 'value' as a parameter in extracted method signature");
    }

    [Test]
    [Description("Extracting a string return must produce string return type")]
    public async Task ExtractMethod_ReturnString_HasStringReturnType()
    {
        const string source = @"
public class Formatter
{
    public string Format(string input)
    {
        return input.Trim().ToUpperInvariant();
    }
}";
        SetSource(source, "Formatter.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Formatter.cs", "NormalizeInput", "return input.Trim().ToUpperInvariant()");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("string NormalizeInput("),
            "Should have string return type");
    }

    [Test]
    [Description("Invalid method name returns Fail with a descriptive error")]
    public async Task ExtractMethod_InvalidMethodName_ReturnsFail()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var result = await _engine.ExtractMethodSafeAsync("C.cs", "123Invalid", "int x = 1");

        Assert.That(!result.IsError, Is.False,
            "Invalid C# identifier should return Fail");
        Assert.That(result.Error, Does.Contain("123Invalid").Or.Contain("identifier"),
            "ErrorData should mention the invalid name");
    }

    [Test]
    [Description("contextSnippet that doesn't exist in the file throws ToolNotFoundException")]
    public async Task ExtractMethod_SnippetNotFound_ThrowsNotFound()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ExtractMethodSafeAsync(
            "C.cs", "ExtractedMethod", "this snippet does not exist anywhere"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("File not in the loaded solution throws ToolNotFoundException with ErrorCode NotFound")]
    public async Task ExtractMethod_FileNotInSolution_ThrowsNotFound()
    {
        SetSource("public class C { }", "C.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ExtractMethodSafeAsync(
            @"C:\not\in\solution.cs", "NewMethod", "some code"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Description("Static method extraction preserves static modifier on extracted method")]
    public async Task ExtractMethod_InStaticMethod_ExtractedMethodIsAlsoStatic()
    {
        const string source = @"
public class MathHelper
{
    public static int Compute(int input)
    {
        return input * input;
    }
}";
        SetSource(source, "MathHelper.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "MathHelper.cs", "Square", "return input * input");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("static"),
            "Extracted method inside a static method should also be static");
    }

    [Test]
    [Description("Call site in the original method is replaced with the extracted method call")]
    public async Task ExtractMethod_ReplacesCallSiteCorrectly()
    {
        const string source = @"
public class Counter
{
    public int Triple(int n)
    {
        return n * 3;
    }
}";
        SetSource(source, "Counter.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Counter.cs", "ComputeTriple", "return n * 3");

        Assert.That(!result.IsError, Is.True, result.Error);
        // The original return statement should be replaced with a call to the new method
        Assert.That(result.UpdatedContent, Does.Contain("return ComputeTriple("),
            "Original call site should call the extracted method");
        // The extracted method body should contain the original code
        Assert.That(result.UpdatedContent, Does.Contain("n * 3"),
            "Extracted method should contain the original statements");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Regression Guards -> Specific failure modes discovered during live
    // 36-tool battery test against ExpressRecipe (session d717a42b, 2026-04)
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Regression guard: workspace-first read must succeed when the file is only in memory, "
                 + "not on disk. This was the root cause of 8 test failures: the original implementation "
                 + "used File.ReadAllTextAsync(filePath) exclusively. Tests pass only bare filenames "
                 + "(e.g. 'AuthUser.cs'), which resolve to the test bin directory where no .cs files "
                 + "exist, causing FileNotFoundException. Fix: check CurrentSolution first.")]
    public async Task GenerateToStringSafe_WorkspaceFirstRead_NoDiskFileRequired()
    {
        // File exists only in the in-memory workspace -> no physical .cs file on disk.
        // If the engine regresses to disk-only reading, this test catches it immediately.
        const string source = @"
public class WorkspaceOnlyModel
{
    public Guid Id { get; set; }
    public string Tag { get; set; }
    public int Priority { get; set; }
}";
        SetSource(source, "WorkspaceOnlyModel.cs");

        var result = await _engine.GenerateToStringSafeAsync("WorkspaceOnlyModel.cs", "WorkspaceOnlyModel");

        Assert.That(!result.IsError, Is.True,
            "WORKSPACE-FIRST-READ REGRESSION: GenerateToStringSafeAsync must read from the "
            + "Roslyn workspace when the file isn't on disk. If this fails, the engine has "
            + "regressed to disk-only reading (File.ReadAllTextAsync without workspace fallback).");
        Assert.That(result.UpdatedContent, Does.Contain("{Id}"), "Id must appear in output");
        Assert.That(result.UpdatedContent, Does.Contain("{Tag}"), "Tag must appear in output");
    }

    [Test]
    [Description("Regression guard: CS8086 must not be generated. "
                 + "The brace preceding the member list must be DOUBLED ({{ not {). "
                 + "Single { in an interpolated string starts an interpolation hole - if the "
                 + "hole is not a valid expression, C# emits CS8086. This test compiles the output "
                 + "and specifically checks for CS8086 (not just any error).")]
    public async Task GenerateToStringSafe_GeneratedCode_NoCS8086()
    {
        const string source = @"
public class Entity
{
    public int Id { get; set; }
    public string Name { get; set; }
    public bool Active { get; set; }
}";
        SetSource(source, "Entity.cs");

        var result = await _engine.GenerateToStringSafeAsync("Entity.cs", "Entity");

        Assert.That(!result.IsError, Is.True, result.Error);

        var tree = CSharpSyntaxTree.ParseText(result.UpdatedContent!);
        var compilation = CSharpCompilation.Create("CS8086Test",
            syntaxTrees: [tree],
            options: new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary),
            references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

        var cs8086 = compilation.GetDiagnostics()
            .Where(d => d.Id == "CS8086")
            .ToList();

        Assert.That(cs8086, Is.Empty,
            "CS8086-REGRESSION: CS8086 ('A interpolated string hole may not contain an "
            + "interpolated string') must not appear. This error is caused by unescaped literal "
            + "braces (using { instead of {{ around member names). "
            + string.Join("; ", cs8086.Select(d => d.GetMessage())));
    }

    [Test]
    [Description("Struct types must be supported the same as classes.")]
    public async Task GenerateToStringSafe_StructType_Works()
    {
        const string source = @"
public struct Vector3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}";
        SetSource(source, "Vector3.cs");

        var result = await _engine.GenerateToStringSafeAsync("Vector3.cs", "Vector3");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{{ "), "Struct must use escaped braces");
        Assert.That(result.UpdatedContent, Does.Contain("{X}"), "X must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{Y}"), "Y must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{Z}"), "Z must appear");
    }

    [Test]
    [Description("Type declared inside a namespace (the common real-world pattern) must be found correctly.")]
    public async Task GenerateToStringSafe_TypeInNamespace_Works()
    {
        const string source = @"
namespace ExpressRecipe.Models
{
    public class Product
    {
        public Guid ProductId { get; set; }
        public string Name { get; set; }
        public decimal Price { get; set; }
    }
}";
        SetSource(source, "Product.cs");

        var result = await _engine.GenerateToStringSafeAsync("Product.cs", "Product");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{ProductId}"), "ProductId must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{Name}"), "Name must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{Price}"), "Price must appear");
    }

    [Test]
    [Description("Init-only properties (C# 9+, common in modern models) must be included.")]
    public async Task GenerateToStringSafe_InitOnlyProperties_AreIncluded()
    {
        const string source = @"
public class ImmutableDto
{
    public Guid Id { get; init; }
    public string Name { get; init; }
    public DateTime CreatedAt { get; init; }
}";
        SetSource(source, "ImmutableDto.cs");

        var result = await _engine.GenerateToStringSafeAsync("ImmutableDto.cs", "ImmutableDto");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{Id}"), "Id must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{Name}"), "Name must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{CreatedAt}"), "CreatedAt must appear");
    }

    [Test]
    [Description("Class with a single property produces valid output (not just multi-member classes).")]
    public async Task GenerateToStringSafe_SingleMember_Works()
    {
        const string source = @"
public class Wrapper
{
    public string Value { get; set; }
}";
        SetSource(source, "Wrapper.cs");

        var result = await _engine.GenerateToStringSafeAsync("Wrapper.cs", "Wrapper");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("{Value}"), "Value must appear");
        Assert.That(result.UpdatedContent, Does.Contain("{{ "), "Opening escaped brace required");
        Assert.That(result.UpdatedContent, Does.Contain(" }}"), "Closing escaped brace required");
    }

    [Test]
    [Description("Class with many properties (5+) produces output with all members. "
                 + "Guards against off-by-one errors in the member iteration loop.")]
    public async Task GenerateToStringSafe_ManyMembers_AllIncluded()
    {
        const string source = @"
public class BigModel
{
    public Guid Id { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string Email { get; set; }
    public int Age { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}";
        SetSource(source, "BigModel.cs");

        var result = await _engine.GenerateToStringSafeAsync("BigModel.cs", "BigModel");

        Assert.That(!result.IsError, Is.True, result.Error);

        var allMembers = new[] { "Id", "FirstName", "LastName", "Email", "Age", "IsActive", "CreatedAt" };
        foreach (var member in allMembers)
        {
            Assert.That(result.UpdatedContent, Does.Contain($"{{{member}}}"),
                $"Member '{member}' must be included in the generated ToString");
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    // ExtractMethodTool -> additional regression guards
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Regression guard (Bug #12): generic return types (List<T>, Task<T>) must preserve "
                 + "the full generic signature. void is never acceptable for a value-returning block.")]
    public async Task ExtractMethod_GenericListReturn_HasCorrectReturnType()
    {
        const string source = @"
using System.Collections.Generic;
public class DataFactory
{
    public List<string> Build(string a, string b)
    {
        return new List<string> { a, b };
    }
}";
        SetSource(source, "DataFactory.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "DataFactory.cs", "CreatePair", "return new List<string> { a, b }");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Not.Contain("void CreatePair("),
            "GENERIC-RETURN REGRESSION (Bug #12): must not generate void for a List<string> return");
        // Return type should contain "List" (full generic may vary by display format)
        Assert.That(result.UpdatedContent, Does.Contain("List"),
            "Return type must reference 'List'");
    }

    [Test]
    [Description("bool return type must be preserved correctly (not void).")]
    public async Task ExtractMethod_BoolReturn_HasCorrectReturnType()
    {
        const string source = @"
public class Validator
{
    public bool Validate(int value)
    {
        return value > 0;
    }
}";
        SetSource(source, "Validator.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Validator.cs", "IsPositive", "return value > 0");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Not.Contain("void IsPositive("),
            "Must NOT be void for a bool-returning extraction (Bug #12 regression)");
        Assert.That(result.UpdatedContent, Does.Contain("bool IsPositive("),
            "Must have bool return type");
    }

    [Test]
    [Description("Regression guard: extracting a method in a class with multiple methods must work. "
                 + "The engine must append the new method to the end of the type, not overwrite siblings.")]
    public async Task ExtractMethod_ClassWithMultipleMethods_PreservesAllMethods()
    {
        const string source = @"
public class Service
{
    public string GetName() => ""test"";

    public int Compute(int x)
    {
        return x * x;
    }

    public void Log(string msg) { }
}";
        SetSource(source, "Service.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Service.cs", "Square", "return x * x");

        Assert.That(!result.IsError, Is.True, result.Error);
        // All three original methods must still be present
        Assert.That(result.UpdatedContent, Does.Contain("GetName"),
            "GetName must be preserved after extraction");
        Assert.That(result.UpdatedContent, Does.Contain("Log"),
            "Log must be preserved after extraction");
        // The extracted method must appear
        Assert.That(result.UpdatedContent, Does.Contain("Square"),
            "Extracted method Square must be present");
    }

    [Test]
    [Description("Extracting from inside an if block (the exact pattern from AuthRepository during "
                 + "the ExpressRecipe live test) must produce the correct return type.")]
    public async Task ExtractMethod_ReturnInsideIfBlock_HasCorrectReturnType()
    {
        const string source = @"
public class AuthUserMapper
{
    public AuthResult Map(bool success, string user)
    {
        if (success)
        {
            return new AuthResult { User = user };
        }
        return new AuthResult();
    }
}

public class AuthResult
{
    public string User { get; set; }
}";
        SetSource(source, "AuthUserMapper.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "AuthUserMapper.cs", "CreateAuthResult", "return new AuthResult { User = user }");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Not.Contain("void CreateAuthResult("),
            "Must NOT be void for an object-returning extraction inside an if block "
            + "(exact pattern from AuthRepository ExpressRecipe live test - Bug #12 regression)");
        Assert.That(result.UpdatedContent, Does.Contain("AuthResult CreateAuthResult("),
            "Must have AuthResult return type");
    }

    private const string ContosoOrdersLikeSource = @"
public class Order
{
    private readonly System.Collections.Generic.List<OrderLine> _lines = new();

    public string BuildOrderSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(""header"");

        decimal runningTotal = 0m;
        int totalUnits = 0;
        foreach (var line in _lines)
        {
            runningTotal += line.Quantity * line.UnitPrice;
            totalUnits += line.Quantity;
        }
        sb.AppendLine(""footer"");

        return sb.ToString();
    }
}

public class OrderLine
{
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}";

    [Test]
    [Description("Regression (ContosoOrders live agent run): a contextSnippet naming a whole "
                 + "multi-statement block (declarations + the foreach that consumes them) must "
                 + "extract that entire block, including the loop itself, as a single call - not "
                 + "a per-iteration call.")]
    public async Task ExtractMethod_WholeBlockSnippetSpanningForeach_ExtractsEntireBlockAsOneCall()
    {
        SetSource(ContosoOrdersLikeSource, "Order.cs");

        var snippet = "decimal runningTotal = 0m;\n        int totalUnits = 0;\n        foreach (var line in _lines)\n        {\n            runningTotal += line.Quantity * line.UnitPrice;\n            totalUnits += line.Quantity;\n        }";

        var result = await _engine.ExtractMethodSafeAsync("Order.cs", "ComputeTotals", snippet);

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("foreach"),
            "ComputeTotals must contain the foreach loop, not just its first statement");
        Assert.That(result.UpdatedContent, Does.Contain("totalUnits"),
            "ComputeTotals must account for totalUnits, not silently drop it");
        Assert.That(result.UpdatedContent, Does.Not.Contain("ComputeTotals(runningTotal, line)"),
            "Must not degrade into a per-line call inside the original loop - the whole block " +
            "including the loop itself must move into the new method");
    }

    [Test]
    [Description("Regression (ContosoOrders live agent run): a contextSnippet that matches only "
                 + "ONE statement inside a loop body - while a sibling statement in that same body "
                 + "is left out, and the statement depends on state declared outside the loop (an "
                 + "accumulator pattern) - must be refused rather than silently extracted. The prior "
                 + "behavior extracted just that one statement into a method called once per "
                 + "iteration, silently dropping the sibling statement and the loop from the "
                 + "extraction while still reporting IsSuccess=true.")]
    public async Task ExtractMethod_SingleStatementSnippetInsideAccumulatorLoop_RefusesAmbiguousExtraction()
    {
        SetSource(ContosoOrdersLikeSource, "Order.cs");

        var snippet = "runningTotal += line.Quantity * line.UnitPrice;";

        var result = await _engine.ExtractMethodSafeAsync("Order.cs", "ComputeTotals", snippet);

        Assert.That(!result.IsError, Is.False,
            "Must refuse rather than silently produce a per-iteration call that drops totalUnits");
        Assert.That(result.Error, Does.Contain("loop"),
            "ErrorData should explain the loop-body ambiguity");
        Assert.That(result.Error, Does.Contain("totalUnits"),
            "ErrorData should name the sibling statement that would be left behind");
    }

    [Test]
    [Description("Regression (ContosoOrders live agent run, attempt 4): a contextSnippet matching "
                 + "only the accumulator's INITIALIZATION statement, sitting immediately BEFORE the "
                 + "foreach that actually accumulates into it (not inside the loop body), must be "
                 + "refused the same way the inside-the-loop variant is. The prior guard only fired "
                 + "when block.Parent was itself a loop construct, so this shape slipped through: "
                 + "the tool extracted just 'decimal runningTotal = 0m;' into a method that always "
                 + "returns 0, silently stranding the foreach and totalUnits in the caller while "
                 + "still reporting IsSuccess=true.")]
    public async Task ExtractMethod_SingleStatementSnippetImmediatelyBeforeAccumulatorLoop_RefusesAmbiguousExtraction()
    {
        SetSource(ContosoOrdersLikeSource, "Order.cs");

        var snippet = "decimal runningTotal = 0m;";

        var result = await _engine.ExtractMethodSafeAsync("Order.cs", "ComputeTotals", snippet);

        Assert.That(!result.IsError, Is.False,
            "Must refuse rather than silently produce a method that always returns 0 and strands the foreach");
        Assert.That(result.Error, Does.Contain("loop"),
            "ErrorData should explain the followed-by-a-loop ambiguity");
    }

    private const string StringBuilderFlowsIntoSelectionSource = @"
public class Order
{
    private readonly System.Collections.Generic.List<OrderLine> _lines = new();

    public string BuildOrderSummary()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(""header"");

        decimal runningTotal = 0m;
        int totalUnits = 0;
        foreach (var line in _lines)
        {
            runningTotal += line.Quantity * line.UnitPrice;
            totalUnits += line.Quantity;
        }
        sb.AppendLine($""Total units: {totalUnits}"");

        return sb.ToString();
    }
}

public class OrderLine
{
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}";

    [Test]
    [Description("Regression (ContosoOrders live agent run, attempt 3): when the selected block "
                 + "itself calls a method on a variable declared earlier in the same method (e.g. "
                 + "sb.AppendLine(...) on a StringBuilder that flows in via DataFlowsIn), the "
                 + "generated parameter must NOT be nullable. The prior bug copied Roslyn's "
                 + "flow-state NullableAnnotation verbatim into the synthesized parameter type, "
                 + "producing 'StringBuilder? sb' for a variable that is unconditionally constructed "
                 + "and never reassigned - and the generated body dereferenced it with no null check, "
                 + "producing a live CS8602 warning that did not exist before extraction.")]
    public async Task ExtractMethod_SelectionUsesEarlierDeclaredReferenceType_ParameterIsNotNullable()
    {
        SetSource(StringBuilderFlowsIntoSelectionSource, "Order.cs");

        var snippet = "decimal runningTotal = 0m;\n        int totalUnits = 0;\n        foreach (var line in _lines)\n        {\n            runningTotal += line.Quantity * line.UnitPrice;\n            totalUnits += line.Quantity;\n        }\n        sb.AppendLine($\"Total units: {totalUnits}\");";

        var result = await _engine.ExtractMethodSafeAsync("Order.cs", "ComputeTotals", snippet);

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Not.Contain("StringBuilder? sb"),
            "The synthesized 'sb' parameter must not be nullable - 'sb' is never null at this point, " +
            "the '?' came from flow-state analysis, not the variable's real declared nullability");
        Assert.That(result.UpdatedContent, Does.Contain("StringBuilder sb"),
            "The synthesized parameter should still be typed StringBuilder, just not nullable");
    }

    [Test]
    public async Task AnalyzeSwitchForPatternConversion_SnippetOnNonSwitch_BlockingReasonNamesFoundKind()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeSwitchForPatternConversionAsync("C.cs", "int x = 1;", null, null);

        Assert.That(analysis.BlockingReason, Does.Contain("no switch statement is there"));
        Assert.That(analysis.BlockingReason, Does.Contain("LocalDeclarationStatement"));
    }

    [Test]
    public async Task ConvertStringFormatToInterpolatedSmart_SnippetOnNonFormatCall_MessageNamesFoundKind()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var result = await _engine.ConvertStringFormatToInterpolatedSmartAsync("C.cs", "int x = 1;", null, null);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Message, Does.Contain("no string.Format() call is there"));
        Assert.That(result.Message, Does.Contain("LocalDeclarationStatement"));
    }

    [Test]
    public async Task AnalyzeForeachForLinqConversion_SnippetOnNonForeach_BlockingReasonNamesFoundKind()
    {
        const string source = @"
public class C
{
    public void M()
    {
        int x = 1;
    }
}";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeForeachForLinqConversionAsync("C.cs", "int x = 1;", null, null);

        Assert.That(analysis.BlockingReason, Does.Contain("no foreach statement is there"));
        Assert.That(analysis.BlockingReason, Does.Contain("LocalDeclarationStatement"));
    }

    [Test]
    public async Task AnalyzeForeachForLinqConversion_SnippetNoMatch_KeepsFacts()
    {
        // Sixty long lines: the closest window alone exceeds the message budget, so the candidate is shortened (CandidateTruncated).
        var padding = new string('x', 200);
        var longLines = Enumerable.Range(0, 60).Select(i => $"        var value{i} = Compute(\"{padding}\");").ToArray();
        var fileLines = (string[])longLines.Clone();
        fileLines[30] = "        var value30 = Compute(\"changed in the file\");";
        var snippetLines = (string[])longLines.Clone();
        snippetLines[10] = "        var value10 = Compute(\"changed in the snippet\");";
        var source = "public class C\n{\n    public void M()\n    {\n" + string.Join("\n", fileLines) + "\n    }\n}\n";
        SetSource(source, "C.cs");

        var analysis = await _engine.AnalyzeForeachForLinqConversionAsync("C.cs", string.Join("\n", snippetLines), null, null);

        Assert.That(analysis.Facts.OfType<SnippetHint>().Select(h => h.Key), Does.Contain(SnippetHintKey.CandidateTruncated));
    }

    [Test]
    public async Task ExtractMethod_SnippetOnlyNestedBlockBrace_ReturnsBroaderSnippetAdvice()
    {
        const string source = @"
public class C
{
    public void M(int a)
    {
        if (a > 0)
        {
            int x = 1;
        }
    }
}";
        SetSource(source, "C.cs");

        var result = await _engine.ExtractMethodSafeAsync("C.cs", "ExtractedMethod", "{", "if (a > 0)", null);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.Message, Does.Contain("no statement is there"));
        Assert.That(result.Message, Does.Contain("Try a broader snippet"));
    }
}
