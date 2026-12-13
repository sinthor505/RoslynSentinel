using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// Tests for CloneDetectionEngine, OutParamRefactoringEngine,
/// and the two new AntiPatternEngine methods added in this sprint.
/// </summary>
[TestFixture]
public class NewFeaturesTests
{
    private IWorkspaceManager _workspaceManager;
    private CloneDetectionEngine _cloneEngine;
    private OutParamRefactoringEngine _outParamEngine;
    private AntiPatternEngine _antiPatternEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _cloneEngine = new CloneDetectionEngine(_workspaceManager);
        _outParamEngine = new OutParamRefactoringEngine(_workspaceManager);
        _antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultipleFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // CloneDetectionEngine -> FindDuplicateBlocksInClassAsync
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    public async Task CloneInClass_DetectsDuplicateBlocks_AcrossMethodsInSameClass()
    {
        // Two methods with the same 4-statement body shape -> should detect one group with 2 occurrences.
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = 2;
        int z = x + y;
        System.Console.WriteLine(z);
    }

    public void Beta()
    {
        int a = 1;
        int b = 2;
        int c = a + b;
        System.Console.WriteLine(c);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Not.Empty, "Expected at least one duplicate group");
        var group = groups.First();
        Assert.That(group.Occurrences.Count, Is.EqualTo(2), "Both methods should appear as occurrences");
        Assert.That(group.StatementCount, Is.EqualTo(4));
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInClass_NoDuplicates_WhenMethodBodiesDiffer()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
        System.Console.WriteLine(y);
    }

    public void Beta()
    {
        string s = ""hello"";
        int len = s.Length;
        System.Console.WriteLine(len);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 3);

        Assert.That(groups, Is.Empty);
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInClass_RespectsMinStatements_DoesNotFlagSmallerBlocks()
    {
        // Two methods with 2 identical statements -> below the threshold of 4.
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Empty, "Should not flag blocks smaller than minStatements");
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInClass_RespectsMinStatements_FlagsBlocksAtThreshold()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 2);

        Assert.That(groups, Is.Not.Empty, "Should flag blocks at minStatements=2");
        Assert.That(groups[0].StatementCount, Is.EqualTo(2));
        var methodNames = groups[0].Occurrences.Select(o => o.MethodName).ToHashSet();
        Assert.That(methodNames, Does.Contain("Alpha"), "Alpha should be one occurrence");
        Assert.That(methodNames, Does.Contain("Beta"), "Beta should be one occurrence");
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    public async Task CloneInClass_HasControlFlowExit_TrueWhenReturnInBlock()
    {
        SetSource(@"
public class MyService
{
    public int Alpha()
    {
        int x = 1;
        int y = x + 2;
        if (y > 0) return y;
        return 0;
    }

    public int Beta()
    {
        int a = 1;
        int b = a + 2;
        if (b > 0) return b;
        return 0;
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 3);

        // At least one group should have HasControlFlowExit = true
        var exitGroup = groups.FirstOrDefault(g => g.HasControlFlowExit);
        Assert.That(exitGroup, Is.Not.Null, "Should detect control flow exit in clone block");
        Assert.That(exitGroup!.StatementCount, Is.GreaterThanOrEqualTo(3));
        var exitMethodNames = exitGroup.Occurrences.Select(o => o.MethodName).ToHashSet();
        Assert.That(exitMethodNames, Does.Contain("Alpha").And.Contain("Beta"), "Both methods should contribute the exiting clone");
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    public async Task CloneInClass_HasControlFlowExit_FalseWhenNoReturn()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
        int z = y * 3;
        System.Console.WriteLine(z);
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
        int c = b * 3;
        System.Console.WriteLine(c);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Not.Empty);
        Assert.That(groups[0].HasControlFlowExit, Is.False);
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInClass_ReturnsEmpty_WhenFileNotFound()
    {
        SetSource("public class C { public void M() { int x = 1; } }", "C.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("DoesNotExist.cs", "C", minStatements: 2);

        Assert.That(groups, Is.Empty);
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInClass_ReturnsEmpty_WhenClassNotFound()
    {
        SetSource("public class C { public void M() { int x = 1; } }", "C.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("C.cs", "NonExistentClass", minStatements: 2);

        Assert.That(groups, Is.Empty);
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    [Category("DuplicateBlockLocation")] // sentinel:auto-category
    public async Task CloneInClass_OccurrencesHaveCorrectMethodNames()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
        int z = y * 3;
        System.Console.WriteLine(z);
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
        int c = b * 3;
        System.Console.WriteLine(c);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Not.Empty);
        var methodNames = groups[0].Occurrences.Select(o => o.MethodName).ToHashSet();
        Assert.That(methodNames, Does.Contain("Alpha"));
        Assert.That(methodNames, Does.Contain("Beta"));
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    [Category("DuplicateBlockLocation")] // sentinel:auto-category
    public async Task CloneInClass_OccurrencesHaveValidLineNumbers()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
        int z = y * 3;
        System.Console.WriteLine(z);
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
        int c = b * 3;
        System.Console.WriteLine(c);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Not.Empty);
        foreach (var occ in groups[0].Occurrences)
        {
            Assert.That(occ.StartLine, Is.GreaterThan(0));
            Assert.That(occ.EndLine, Is.GreaterThanOrEqualTo(occ.StartLine));
        }
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    public async Task CloneInClass_SnippetPreview_IsPopulated()
    {
        SetSource(@"
public class MyService
{
    public void Alpha()
    {
        int x = 1;
        int y = x + 2;
        int z = y * 3;
        System.Console.WriteLine(z);
    }

    public void Beta()
    {
        int a = 1;
        int b = a + 2;
        int c = b * 3;
        System.Console.WriteLine(c);
    }
}", "MyService.cs");

        var groups = await _cloneEngine.FindDuplicateBlocksInClassAsync("MyService.cs", "MyService", minStatements: 4);

        Assert.That(groups, Is.Not.Empty);
        Assert.That(groups[0].SnippetPreview, Does.Match("^int [xa] = 1;$"), "Preview should be the first statement of the first clone window");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // CloneDetectionEngine -> FindDuplicateBlocksInHierarchyAsync
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    [Category("DuplicateBlockGroup")] // sentinel:auto-category
    [Category("DuplicateBlockLocation")] // sentinel:auto-category
    public async Task CloneInHierarchy_DetectsClones_AcrossDerivedClasses()
    {
        SetMultipleFiles(
            ("Base.cs", @"
public abstract class Base
{
    public virtual void OnStart() { }
}"),
            ("Child1.cs", @"
public class Child1 : Base
{
    public void ProcessData()
    {
        int x = 1;
        int y = x + 2;
        int z = y * 3;
        System.Console.WriteLine(z);
    }
}"),
            ("Child2.cs", @"
public class Child2 : Base
{
    public void ProcessData()
    {
        int a = 1;
        int b = a + 2;
        int c = b * 3;
        System.Console.WriteLine(c);
    }
}"));

        var groups = (await _cloneEngine.FindDuplicateBlocksInHierarchyAsync("Base", minStatements: 4)).Groups;

        Assert.That(groups, Is.Not.Empty, "Should detect clones across derived classes");
        var typeNames = groups[0].Occurrences.Select(o => o.ContainingType).ToHashSet();
        Assert.That(typeNames.Count, Is.GreaterThan(1), "Occurrences should span multiple types");
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInHierarchy_ThrowsNotFound_WhenTypeNotFound()
    {
        SetSource("public class C { public void M() { int x = 1; } }", "C.cs");

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(
            () => _cloneEngine.FindDuplicateBlocksInHierarchyAsync("DoesNotExist", minStatements: 2));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
    }

    [Test]
    [Category("CloneDetectionEngine")] // sentinel:auto-category
    public async Task CloneInHierarchy_NoDuplicates_WhenDerivedMethodsDiffer()
    {
        SetMultipleFiles(
            ("Base.cs", "public abstract class Base { }"),
            ("Child1.cs", @"
public class Child1 : Base
{
    public void DoA()
    {
        int x = 1;
        string s = x.ToString();
        System.Console.WriteLine(s);
    }
}"),
            ("Child2.cs", @"
public class Child2 : Base
{
    public void DoB()
    {
        double d = 3.14;
        int r = (int)d;
        System.Console.WriteLine(r);
    }
}"));

        var groups = (await _cloneEngine.FindDuplicateBlocksInHierarchyAsync("Base", minStatements: 3)).Groups;

        Assert.That(groups, Is.Empty);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // AntiPatternEngine -> FindMultipleOutParameterMethodsAsync
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    public async Task FindMultipleOutParams_DetectsMethodWithTwoOutParams()
    {
        SetSource(@"
public class MyParser
{
    public void Parse(string input, out int number, out bool success)
    {
        success = int.TryParse(input, out number);
    }
}", "MyParser.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("MyParser.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].MethodName, Is.EqualTo("Parse"));
        Assert.That(findings[0].OutParamNames, Does.Contain("number"));
        Assert.That(findings[0].OutParamNames, Does.Contain("success"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindMultipleOutParams_DoesNotFlag_MethodWithOnlyOneOutParam()
    {
        SetSource(@"
public class MyService
{
    public bool TryGet(string key, out string value)
    {
        value = ""test"";
        return true;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("MyService.cs");

        Assert.That(findings, Is.Empty, "Single out param should not be flagged");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindMultipleOutParams_DoesNotFlag_MethodWithNoOutParams()
    {
        SetSource(@"
public class MyService
{
    public string Process(string input, int count) => input.Substring(0, count);
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("MyService.cs");

        Assert.That(findings, Is.Empty);
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    public async Task FindMultipleOutParams_SuggestsCorrectTuple_ForVoidReturn()
    {
        SetSource(@"
public class Parser
{
    public void Parse(string s, out int num, out bool ok)
    {
        ok = int.TryParse(s, out num);
    }
}", "Parser.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("Parser.cs");

        Assert.That(findings, Is.Not.Empty);
        // Void method: suggested tuple should have both out params but no extra 'result' prefix
        Assert.That(findings[0].SuggestedTupleReturn, Does.Contain("num"));
        Assert.That(findings[0].SuggestedTupleReturn, Does.Contain("ok"));
        Assert.That(findings[0].CurrentReturnType, Is.EqualTo("void"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    public async Task FindMultipleOutParams_SuggestsCorrectTuple_ForNonVoidReturn()
    {
        SetSource(@"
public class Parser
{
    public bool TryParseMultiple(string s, out int num, out string text)
    {
        num = 0;
        text = s;
        return true;
    }
}", "Parser.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("Parser.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].CurrentReturnType, Is.EqualTo("bool"));
        // Non-void: tuple should include the original return type as 'result'
        Assert.That(findings[0].SuggestedTupleReturn, Does.Contain("result"));
        Assert.That(findings[0].SuggestedTupleReturn, Does.Contain("num"));
        Assert.That(findings[0].SuggestedTupleReturn, Does.Contain("text"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    public async Task FindMultipleOutParams_DetectsThreeOutParams()
    {
        SetSource(@"
public class MultiOut
{
    public void GetAll(string input, out int a, out string b, out bool c)
    {
        a = 1; b = input; c = true;
    }
}", "MultiOut.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("MultiOut.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].OutParamNames.Count, Is.EqualTo(3));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    public async Task FindMultipleOutParams_PopulatesContainingType()
    {
        SetSource(@"
public class MyClass
{
    public void M(out int x, out int y) { x = 1; y = 2; }
}", "MyClass.cs");

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("MyClass.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].ContainingType, Is.EqualTo("MyClass"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindMultipleOutParams_ScansWholeProject_WhenNoFileSpecified()
    {
        SetMultipleFiles(
            ("A.cs", "public class A { public void M(out int x, out int y) { x=1; y=2; } }"),
            ("B.cs", "public class B { public void N(out string a, out string b) { a=\"\"; b=\"\"; } }"));

        var findings = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync();

        Assert.That(findings.Count, Is.EqualTo(2), "Both files should be scanned");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // AntiPatternEngine -> FindValueTypeMutationIntentAsync
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_Flags_IntParamReassignedNotReturned()
    {
        SetSource(@"
public class Calculator
{
    public void Double(int value)
    {
        value = value * 2;
    }
}", "Calculator.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("Calculator.cs");

        Assert.That(findings, Is.Not.Empty);
        var finding = findings.First(f => f.Pattern == "ValueTypeParameterReassigned");
        Assert.That(finding.Description, Does.Contain("value"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_Flags_BoolParamReassignedNotReturned()
    {
        SetSource(@"
public class MyService
{
    public void Toggle(bool flag)
    {
        flag = !flag;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].Pattern, Is.EqualTo("ValueTypeParameterReassigned"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_DoesNotFlag_WhenValueTypeIsReturned()
    {
        SetSource(@"
public class Calculator
{
    public int Double(int value)
    {
        value = value * 2;
        return value;
    }
}", "Calculator.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("Calculator.cs");

        Assert.That(findings, Is.Empty, "Should not flag when the reassigned value is returned");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_DoesNotFlag_RefParam()
    {
        SetSource(@"
public class MyService
{
    public void Increment(ref int value)
    {
        value = value + 1;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        Assert.That(findings, Is.Empty, "ref params are intentionally pass-by-reference - should not be flagged");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_DoesNotFlag_OutParam()
    {
        SetSource(@"
public class MyService
{
    public bool TryGet(out int value)
    {
        value = 42;
        return true;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        Assert.That(findings, Is.Empty, "out params are intentionally pass-by-reference - should not be flagged");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_DoesNotFlag_MemberAccessAssignment()
    {
        // param.Property = value -> this IS visible to the caller (mutating the object's state)
        SetSource(@"
public class Dto
{
    public string Name { get; set; } = """";
}
public class MyService
{
    public void SetName(Dto dto, string name)
    {
        dto.Name = name;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        // MemberTool access assignment is NOT a reassignment of the parameter reference itself
        Assert.That(findings.Any(f => f.Pattern == "ReferenceTypeParameterReplaced"), Is.False,
            "dto.Name = ... is a member mutation, not a reference replacement");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_Flags_ReferenceTypeParamReplacedWithNew()
    {
        SetSource(@"
public class MyService
{
    public void Process(System.Collections.Generic.List<string> items)
    {
        items = new System.Collections.Generic.List<string>();
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].Pattern, Is.EqualTo("ReferenceTypeParameterReplaced"));
        Assert.That(findings[0].Description, Does.Contain("items"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_DoesNotFlag_ReferenceTypeSimpleAssignment_NonNew()
    {
        // Assigning from another variable, not a 'new' expression -> ambiguous intent, don't flag
        SetSource(@"
public class MyService
{
    private System.Collections.Generic.List<string> _default = new();

    public void Process(System.Collections.Generic.List<string> items)
    {
        items = _default;
    }
}", "MyService.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("MyService.cs");

        // We only flag `= new ...`, not arbitrary reassignments of reference types
        Assert.That(findings.Any(f => f.Pattern == "ReferenceTypeParameterReplaced"), Is.False,
            "Non-new assignment of reference type param should not be flagged");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_SeverityIsWarning()
    {
        SetSource(@"
public class C
{
    public void M(int x) { x = 5; }
}", "C.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("C.cs");

        Assert.That(findings, Is.Not.Empty);
        Assert.That(findings[0].Severity, Is.EqualTo("Warning"));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_ScansWholeProject_WhenNoFileSpecified()
    {
        SetMultipleFiles(
            ("A.cs", "public class A { public void M(int x) { x = 5; } }"),
            ("B.cs", "public class B { public void N(bool flag) { flag = !flag; } }"));

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync();

        Assert.That(findings.Count, Is.GreaterThanOrEqualTo(2), "Both files should be scanned");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task ValueTypeMutation_ReturnsEmpty_WhenNoIssues()
    {
        SetSource(@"
public class Clean
{
    public int Double(int x) => x * 2;
    public void Log(string msg) => System.Console.WriteLine(msg);
}", "Clean.cs");

        var findings = await _antiPatternEngine.FindValueTypeMutationIntentAsync("Clean.cs");

        Assert.That(findings, Is.Empty);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // OutParamRefactoringEngine -> ConvertOutParamsToValueTupleAsync
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_ReturnsFailure_WhenFileNotFound()
    {
        SetSource("public class C { public void M(out int x, out int y) { x=1; y=2; } }", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("DoesNotExist.cs", "M");

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.Message, Does.Contain("not found").IgnoreCase);
        IOperationResult status = result;
        Assert.That(status.IsError, Is.True);
        Assert.That(status.Status, Is.EqualTo(ResultStatus.NotFound));
        Assert.That(result.Code, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result), Does.Not.Contain("\"Status\"").And.Not.Contain("\"Code\"").And.Not.Contain("\"ErrorCode\""));
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_ReturnsFailure_WhenMethodNotFound()
    {
        SetSource("public class C { public void M(out int x, out int y) { x=1; y=2; } }", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "NonExistentMethod");

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.Message, Does.Contain("not found").IgnoreCase);
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_ReturnsFailure_WhenFewerThanTwoOutParams()
    {
        SetSource(@"
public class C
{
    public bool TryGet(string key, out string value)
    {
        value = key;
        return true;
    }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "TryGet");

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.Message, Does.Contain("fewer than 2").IgnoreCase);
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_Succeeds_VoidMethodWithTwoOutParams()
    {
        SetSource(@"
public class MyParser
{
    public void Parse(string input, out int number, out bool success)
    {
        success = int.TryParse(input, out number);
    }
}", "MyParser.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("MyParser.cs", "Parse");

        Assert.That(!result.IsError, Is.True, $"Expected success but got: {result.Message}");
        Assert.That(result.NewSignature, Does.Contain("number"));
        Assert.That(result.NewSignature, Does.Contain("success"));
        Assert.That(result.OriginalSignature, Does.Contain("out int number"));
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_Succeeds_NonVoidMethodWithTwoOutParams()
    {
        SetSource(@"
public class MyParser
{
    public bool TryParse(string input, out int number, out string formatted)
    {
        if (int.TryParse(input, out number))
        {
            formatted = number.ToString(""N0"");
            return true;
        }
        formatted = string.Empty;
        return false;
    }
}", "MyParser.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("MyParser.cs", "TryParse");

        Assert.That(!result.IsError, Is.True, $"Expected success but got: {result.Message}");
        // Non-void return: new signature should contain the original return type + out param types
        Assert.That(result.NewSignature, Does.Contain("number").Or.Contain("formatted"));
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_PopulatesOriginalSignature()
    {
        SetSource(@"
public class C
{
    public void M(int a, out int x, out bool y) { x = a; y = true; }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.OriginalSignature, Is.Not.Null.And.Not.Empty);
        Assert.That(result.OriginalSignature, Does.Contain("out"));
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_ZeroCallSitesRewritten_WhenNoCallers()
    {
        // Method exists but nothing calls it -> call sites = 0 is expected
        SetSource(@"
public class C
{
    public void M(out int x, out int y) { x = 1; y = 2; }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(!result.IsError, Is.True, $"Expected success but got: {result.Message}");
        Assert.That(result.CallSitesRewritten, Is.Zero, "No callers in this solution");
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_ComplexCallSite_KeepsCallAsCodeAndDoesNotCountItAsRewritten()
    {
        SetMultipleFiles(("C.cs", @"
public class C
{
    public bool TryGet(int key, out int a, out int b) { a = key; b = key; return true; }
}"), ("Caller.cs", @"
public class Caller
{
    public void Use(C c)
    {
        if (c.TryGet(1, out var x, out var y))
        {
        }
    }
}"));

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "TryGet");

        Assert.That(result.IsError, Is.False, result.Message);
        var text = result.Changes!.Values.Single(v => v.Contains("class Caller"));
        var root = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetRoot();
        var condition = root.DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IfStatementSyntax>()
            .Single().Condition;
        Assert.That(condition.ToString(), Is.EqualTo("c.TryGet(1)"), text);
        Assert.That(result.CallSitesRewritten, Is.Zero);
        Assert.That(result.CallSiteWarnings, Has.Count.EqualTo(1));
    }

    [Test]
    [Category("OutParamRefactoringEngine")]
    public async Task ConvertOutParams_CallSiteInDeclaringFile_IsRewritten()
    {
        SetSource(@"
public class C
{
    public void M(int s, out int a, out int b) { a = s; b = s; }

    public int Use()
    {
        M(1, out var x, out var y);
        return x + y;
    }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        Assert.That(result.CallSitesRewritten, Is.EqualTo(1));
        var text = result.Changes!.Values.Single();
        Assert.That(OutArgumentCount(text), Is.Zero, text);
        Assert.That(await CompileErrorsAsync(result), Is.Empty, text);
    }

    [Test]
    [Category("OutParamRefactoringEngine")]
    public async Task ConvertOutParams_NegatedCallInDeclaration_KeepsNegationAndWarns()
    {
        SetMultipleFiles(("C.cs", @"
public class C
{
    public bool M(out int a, out int b) { a = 1; b = 2; return true; }
}"), ("Caller.cs", @"
public class Caller
{
    public void Use(C c)
    {
        int a;
        int b;
        var ok = !c.M(out a, out b);
    }
}"));

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        var text = result.Changes!.Values.Single(v => v.Contains("class Caller"));
        var initializer = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.VariableDeclaratorSyntax>()
            .Single(v => v.Identifier.Text == "ok").Initializer!.Value;
        Assert.That(initializer, Is.InstanceOf<Microsoft.CodeAnalysis.CSharp.Syntax.PrefixUnaryExpressionSyntax>(), text);
        Assert.That(result.CallSitesRewritten, Is.Zero);
        Assert.That(result.CallSiteWarnings, Has.Count.EqualTo(1));
    }

    [Test]
    [Category("OutParamRefactoringEngine")]
    public async Task ConvertOutParams_ExistingVariablesAndFields_ProduceCompilingCallSites()
    {
        SetMultipleFiles(("C.cs", @"
public class C
{
    public bool M(out int a, out int b) { a = 1; b = 2; return true; }
}"), ("Caller.cs", @"
public class Caller
{
    private int _count;

    public int Use(C c)
    {
        int y;
        bool ok;
        c.M(out _count, out y);
        c.M(out _, out var z);
        ok = c.M(out y, out int w);
        bool other = c.M(out var p, out y);
        return _count + y + z + w + p + (ok && other ? 1 : 0);
    }
}"));

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        Assert.That(result.CallSitesRewritten, Is.EqualTo(4));
        var text = result.Changes!.Values.Single(v => v.Contains("class Caller"));
        Assert.That(await CompileErrorsAsync(result), Is.Empty, text);
    }

    [Test]
    [Category("OutParamRefactoringEngine")]
    public async Task ConvertOutParams_ReturnInsideLambda_IsLeftAlone()
    {
        SetSource(@"
public class C
{
    public void M(out int a, out int b)
    {
        System.Func<int> one = () => { return 1; };
        a = one();
        b = 2;
    }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        Assert.That(await CompileErrorsAsync(result), Is.Empty, result.Changes!.Values.Single());
    }

    [Category("OutParamRefactoringEngine")]
    [TestCase("public class C { static int F(out int a, out int b) { a = 1; b = 2; return 3; }\n    public bool M(out int a, out int b) => F(out a, out b) > 0; // note\n}", 3, TestName = "ConvertOutParams_ExpressionBody_ReturnsValue")]
    [TestCase("public class C\n{\n    public void M(out int a, out string b) => (a, b) = (1, \"x\");\n}", 2, TestName = "ConvertOutParams_ExpressionBody_Void")]
    [TestCase("public class C\n{\n    public void M(out int a, out int b)\n        => throw new System.NotSupportedException();\n}", 2, TestName = "ConvertOutParams_ExpressionBody_Throw")]
    [TestCase("public class C\n{\n    public T M<T>(T value, out int a, out int b) where T : class => (a = 1) > (b = 2) ? value : value;\n}", 3, TestName = "ConvertOutParams_ExpressionBody_WithConstraint")]
    [TestCase("public class C\n{\n    public int Use()\n    {\n        var ok = M(out var x, out var y);\n        return ok + x + y;\n        int M(out int a, out int b) => (a = 1) + (b = 2);\n    }\n}", 3, TestName = "ConvertOutParams_ExpressionBody_LocalFunction")]
    public async Task ConvertOutParams_ExpressionBody_ProducesCompilingTupleReturn(string source, int tupleElements)
    {
        SetSource(source, "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        var text = result.Changes!.Values.Single();
        Assert.That(await CompileErrorsAsync(result), Is.Empty, text);

        var converted = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetRoot().DescendantNodes()
            .Select(n => n switch
            {
                Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax m when m.Identifier.Text == "M" => (m.ReturnType, m.Body),
                Microsoft.CodeAnalysis.CSharp.Syntax.LocalFunctionStatementSyntax f when f.Identifier.Text == "M" => (f.ReturnType, f.Body),
                _ => default((Microsoft.CodeAnalysis.CSharp.Syntax.TypeSyntax ReturnType, Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax? Body))
            })
            .Single(d => d.ReturnType != null);
        Assert.That(converted.ReturnType, Is.InstanceOf<Microsoft.CodeAnalysis.CSharp.Syntax.TupleTypeSyntax>(), text);
        Assert.That(((Microsoft.CodeAnalysis.CSharp.Syntax.TupleTypeSyntax)converted.ReturnType).Elements, Has.Count.EqualTo(tupleElements), text);
        Assert.That(converted.Body, Is.Not.Null, text);
    }

    [Test]
    [Category("OutParamRefactoringEngine")]
    public async Task ConvertOutParams_MethodGroupArgument_LeavesOuterCallAndWarns()
    {
        SetMultipleFiles(("C.cs", @"
public delegate void Setter(out int a, out int b);

public class C
{
    public void M(out int a, out int b) { a = 1; b = 2; }
}"), ("Caller.cs", @"
public class Caller
{
    public void Take(int n, Setter s) { }

    public void Use(C c)
    {
        Take(1, c.M);
    }
}"));

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(result.IsError, Is.False, result.Message);
        Assert.That(result.Changes!.Values.Any(v => v.Contains("class Caller")), Is.False);
        Assert.That(result.CallSiteWarnings, Has.Count.EqualTo(1));
    }

    private static int OutArgumentCount(string text) =>
        Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text).GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ArgumentSyntax>()
            .Count(a => a.RefKindKeyword.ValueText == "out");

    private async Task<List<string>> CompileErrorsAsync(OutParamConversionResult result)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        foreach (var change in result.Changes!)
        {
            var name = System.IO.Path.GetFileName((string)change.Key);
            var document = solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == name);
            solution = solution.WithDocumentText(document.Id, Microsoft.CodeAnalysis.Text.SourceText.From(change.Value));
        }

        var compilation = await solution.Projects.Single().GetCompilationAsync();
        return compilation!.GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
    }

    [Test]
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertOutParams_CallSiteWarnings_InitiallyEmpty_WhenNoCallers()
    {
        SetSource(@"
public class C
{
    public void M(out int x, out int y) { x = 1; y = 2; }
}", "C.cs");

        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync("C.cs", "M");

        Assert.That(!result.IsError, Is.True);
        Assert.That(result.CallSiteWarnings, Is.Empty);
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Integration: FindMultipleOutParams -> ConvertOutParamsToValueTuple workflow
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    [Category("OutParamConversionResult")] // sentinel:auto-category
    [Category("OutParamMethodFinding")] // sentinel:auto-category
    [Category("OutParamRefactoringEngine")] // sentinel:auto-category
    public async Task Workflow_DetectThenConvert_Roundtrip()
    {
        // Detect with FindMultipleOutParameterMethodsAsync, then convert using the result.
        SetSource(@"
public class Parser
{
    public void Parse(string input, out int num, out bool ok)
    {
        ok = int.TryParse(input, out num);
    }
}", "Parser.cs");

        // Step 1: detect
        var detections = await _antiPatternEngine.FindMultipleOutParameterMethodsAsync("Parser.cs");
        Assert.That(detections, Is.Not.Empty, "Detection step should find the method");

        var detection = detections[0];
        Assert.That(detection.MethodName, Is.EqualTo("Parse"));

        // Step 2: convert
        var result = await _outParamEngine.ConvertOutParamsToValueTupleAsync(detection.FilePath, detection.MethodName);
        Assert.That(!result.IsError, Is.True, $"Conversion failed: {result.Message}");
    }

    [Test]
    [Category("AntiPatternEngine")]
    public async Task AsyncMigrationProgress_SkippedMethods_DoNotStopTheRestOfTheFileBeingCounted()
    {
        SetSource(@"
using System.Threading;
using System.Threading.Tasks;

public abstract class C
{
    public void Sync() { }
    public async Task First() { await Task.Yield(); }
    public abstract Task Abstract();
    public async void Handler() { await Task.Yield(); }
    public async Task Last(CancellationToken ct) { await Task.Yield(); }
}", "C.cs");

        var report = await _antiPatternEngine.GetAsyncMigrationProgressAsync();

        Assert.That(report.TotalAsyncMethods, Is.EqualTo(2));
        Assert.That(report.WithCancellationToken, Is.EqualTo(1));
        Assert.That(report.AsyncVoidEventHandlers, Is.EqualTo(1));
    }

    // Documents are scanned in parallel; a lost counter update would only show here as an intermittent failure.
    [Test]
    [Category("AntiPatternEngine")]
    public async Task AsyncMigrationProgress_ManyDocuments_CountsEveryMethod()
    {
        const int files = 64;
        const int methodsPerFile = 50;
        var sources = Enumerable.Range(0, files)
            .Select(f => ($"C{f}.cs", $"using System.Threading.Tasks;\npublic class C{f}\n{{\n"
                + string.Concat(Enumerable.Range(0, methodsPerFile).Select(m => $"    public Task M{m}() => Task.CompletedTask;\n"))
                + "}\n"))
            .ToArray();
        SetMultipleFiles(sources);

        var report = await _antiPatternEngine.GetAsyncMigrationProgressAsync();

        Assert.That(report.TotalAsyncMethods, Is.EqualTo(files * methodsPerFile));
    }
}
