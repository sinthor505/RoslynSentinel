using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberOverloadSelectionTests
{
    private static string SaveFixture() => """
        #nullable enable
        public static class Source
        {
            public static int Save(int a) => a;
            public static int Save(string s) => s.Length;
            public static int Save(ref int a) => a;
            public static int Save(System.Collections.Generic.List<string> items) => items.Count;
            public static int Save<T>(T value) => 0;
            public static int Save(string? s, params int[] values) => values.Length;
        }

        public static class Target
        {
        }
        """.ReplaceLineEndings("\r\n");

    private static string SourcePart(string text) => text[..text.IndexOf("public static class Target", StringComparison.Ordinal)];

    private static string TargetPart(string text) => text[text.IndexOf("public static class Target", StringComparison.Ordinal)..];

    private static int CountOf(string text, string token) => (text.Length - text.Replace(token, string.Empty, StringComparison.Ordinal).Length) / token.Length;

    // The printed signatures sit between "in class 'Source': " and ". A bare name"; signatures never contain "; ".
    private static List<string> PrintedSignatures(string message)
    {
        const string marker = "in class 'Source': ";
        var start = message.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = message.IndexOf(". A bare name", start, StringComparison.Ordinal);
        return message[start..end].Split("; ").ToList();
    }

    // The example signature the ambiguity message tells the caller to pass: the text in quotes after "for example ".
    private static string QuotedExample(string message)
    {
        const string marker = "for example \"";
        var start = message.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return message[start..message.IndexOf('"', start)];
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_BareNameWithTwoOverloads_ReturnsAmbiguousListingSignaturesAndWritesNothing()
    {
        var original = SaveFixture();
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(result.ErrorData?.Message, Does.Contain("Save(int)"));
        Assert.That(result.ErrorData?.Message, Does.Contain("Save(string)"));
        var retry = result.Facts.OfType<RoslynSentinel.Common.EngineHints.RetryInputsHint>().Single();
        Assert.That(retry.Set["memberNames"], Is.EqualTo("[\"Save(int)\"]"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_AmbiguousError_PrintedExampleSignatureRoundTrips()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", SaveFixture()));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var refusal = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save"], targetClassName: "Target"));
        Assert.That(refusal.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var message = refusal.ErrorData?.Message ?? string.Empty;
        var example = QuotedExample(message);
        Assert.That(PrintedSignatures(message), Does.Contain(example));
        var moved = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: [example], targetClassName: "Target"));
        Assert.That(moved.IsError, Is.False, $"error: {moved.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(CountOf(TargetPart(text), "Save"), Is.EqualTo(1), "Exactly one overload should move into Target.");
        Assert.That(CountOf(SourcePart(text), "Save"), Is.EqualTo(5), "The other five overloads should stay in Source.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_EveryPrintedSignature_RoundTripsAndMovesExactlyOneOverload()
    {
        using var probe = InMemoryWorkspace.Create(("Refactor.cs", SaveFixture()));
        var probeTools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(probe.Manager);
        var refusal = await TestCall.Run(() => probeTools.MoveMemberTool(reason: "test message", sourceFilePath: probe.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save"], targetClassName: "Target"));
        var signatures = PrintedSignatures(refusal.ErrorData?.Message ?? string.Empty);
        Assert.That(signatures, Has.Count.EqualTo(6));
        foreach (var signature in signatures)
        {
            using var workspace = InMemoryWorkspace.Create(("Refactor.cs", SaveFixture()));
            var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
            var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: [signature], targetClassName: "Target"));
            Assert.That(result.IsError, Is.False, $"{signature}: {result.ErrorData?.Message}");
            var text = workspace.ReadText("Refactor.cs");
            Assert.That(CountOf(TargetPart(text), "Save"), Is.EqualTo(1), $"{signature} should move exactly one overload into Target.");
            Assert.That(CountOf(SourcePart(text), "Save"), Is.EqualTo(5), $"{signature} should leave five overloads in Source.");
        }
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_SignatureSelectsOneOverload_MovesOnlyThatOverload()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", SaveFixture()));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(int)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(TargetPart(text), Does.Contain("Save(int a)"));
        Assert.That(TargetPart(text), Does.Not.Contain("Save(string s)"));
        Assert.That(SourcePart(text), Does.Contain("Save(string s)"));
        Assert.That(SourcePart(text), Does.Not.Contain("Save(int a)"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_AllSignaturesListed_MovesWholeGroup()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", SaveFixture()));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(int)", "Save(string)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(TargetPart(text), Does.Contain("Save(int a)"));
        Assert.That(TargetPart(text), Does.Contain("Save(string s)"));
        Assert.That(SourcePart(text), Does.Not.Contain("Save(int a)"));
        Assert.That(SourcePart(text), Does.Not.Contain("Save(string s)"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_BareNameSingleMethod_StillMovesByName()
    {
        var original = "public static class Source\r\n{\r\n    public static int Only() => 1;\r\n    public static int Other() => 2;\r\n}\r\n\r\npublic static class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Only"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(TargetPart(text), Does.Contain("Only()"));
        Assert.That(SourcePart(text), Does.Not.Contain("Only()"));
        Assert.That(SourcePart(text), Does.Contain("Other()"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_BareNameFieldPropertyAndNestedType_StillMoveByName()
    {
        var original = "public static class Source\r\n{\r\n    public static int Count = 1;\r\n    public static int Prop => 2;\r\n    public static class Nested\r\n    {\r\n    }\r\n}\r\n\r\npublic static class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Count", "Prop", "Nested"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(TargetPart(text), Does.Contain("Count = 1"));
        Assert.That(TargetPart(text), Does.Contain("Prop =>"));
        Assert.That(TargetPart(text), Does.Contain("class Nested"));
        Assert.That(SourcePart(text), Does.Not.Contain("Count = 1"));
        Assert.That(SourcePart(text), Does.Not.Contain("Prop =>"));
        Assert.That(SourcePart(text), Does.Not.Contain("class Nested"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_SignatureMatchesNothing_ReturnsNotFoundListingSignaturesAndWritesNothing()
    {
        var original = SaveFixture();
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(long)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("Save(long)"));
        Assert.That(result.ErrorData?.Message, Does.Contain("Save(int)"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_MixedValidAndUnmatchedSignature_ReturnsNotFoundAndMovesNothing()
    {
        var original = SaveFixture();
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(int)", "Save(long)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData?.Message, Does.Contain("Save(long)"));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "The valid half must not move when the other half is unmatched.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_SignatureWhitespaceIsNormalized_SelectsSameOverloads()
    {
        var original = "using System.Collections.Generic;\r\n\r\npublic static class Source\r\n{\r\n    public static int Save(int a) => a;\r\n    public static int Lookup(Dictionary<string, int> map) => map.Count;\r\n}\r\n\r\npublic static class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save( int )", "Lookup(Dictionary< string , int >)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var text = workspace.ReadText("Refactor.cs");
        Assert.That(TargetPart(text), Does.Contain("Save(int a)"));
        Assert.That(TargetPart(text), Does.Contain("Lookup(Dictionary<string, int> map)"));
        Assert.That(SourcePart(text), Does.Not.Contain("Save(int a)"));
        Assert.That(SourcePart(text), Does.Not.Contain("Lookup("));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_QualifiedTypeName_DoesNotMatchShortTypeAndWritesNothing()
    {
        var original = "public static class Source\r\n{\r\n    public static int Save(int a) => a;\r\n}\r\n\r\npublic static class Target\r\n{\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(System.Int32)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_NullableAnnotationAsWritten_SelectsOnlyMatchingAnnotation()
    {
        var original = "#nullable enable\r\npublic static class Source\r\n{\r\n    public static int Save(string? s) => s?.Length ?? 0;\r\n}\r\n\r\npublic static class Target\r\n{\r\n}\r\n";
        using var nonNullWorkspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(nonNullWorkspace.Manager);
        var nonNull = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: nonNullWorkspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(string)"], targetClassName: "Target"));
        Assert.That(nonNull.IsError, Is.True);
        Assert.That(nonNull.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(nonNullWorkspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");

        using var nullableWorkspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var nullableTools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(nullableWorkspace.Manager);
        var nullable = await TestCall.Run(() => nullableTools.MoveMemberTool(reason: "test message", sourceFilePath: nullableWorkspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save(string?)"], targetClassName: "Target"));
        Assert.That(nullable.IsError, Is.False, $"error: {nullable.ErrorData?.Message}");
        Assert.That(TargetPart(nullableWorkspace.ReadText("Refactor.cs")), Does.Contain("Save(string? s)"));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task MoveMember_BareAndSignatureOfSameMethodMixed_ReturnsAmbiguousAndWritesNothing()
    {
        var original = SaveFixture();
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", original));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf("Refactor.cs"), sourceClassName: "Source", memberNames: ["Save", "Save(int)"], targetClassName: "Target"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(workspace.ReadText("Refactor.cs"), Is.EqualTo(original), "A refused call must not write.");
    }
}
