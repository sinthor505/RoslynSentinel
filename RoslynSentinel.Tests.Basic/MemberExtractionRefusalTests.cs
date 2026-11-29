using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Basic;

/// <summary>
/// The engine refuses a call with a typed reason before it changes anything: one fixture per refusal reason, each
/// asserted on its structured Reason and ErrorCode. A class that is not in the file is a not-found error that
/// carries the class missing-target kind.
/// </summary>
[TestFixture]
public class MemberExtractionRefusalTests
{
    private const string StaticSourceText = """
        public static class S
        {
            public static int M() => 1;
        }
        """;

    private const string PrimaryConstructorSourceText = """
        public class S(int x)
        {
            public int M() => x;
        }
        """;

    private const string SeveralConstructorsSourceText = """
        public class S
        {
            public S() { }

            public S(int x) { }

            public int M() => 1;
        }
        """;

    private const string BaseListSourceText = """
        public class S : Base
        {
            public int M() => 1;
        }

        public class Base { }
        """;

    private const string PlainSourceText = """
        public class S
        {
            public int M() => 1;
        }
        """;

    private const string ListedPropertySourceText = """
        public class S
        {
            public int Prop { get; } = 1;
        }
        """;

    private const string IteratorSourceText = """
        public class S
        {
            public IEnumerable<int> Items()
            {
                yield return 1;
            }
        }
        """;

    private const string TargetDocumentText = """
        public class Target
        {
            public int Value() => 2;
        }
        """;

    // The wrapper field for target "Target" is "_target"; the source already declares a member of that name.
    private const string WrapperFieldTakenSourceText = """
        public class S
        {
            private readonly object _target = new object();

            public int M() => _target.GetHashCode();
        }
        """;

    private const string ClassNotFoundSourceText = """
        public class S
        {
            public int M() => 1;
        }
        """;

    private static IEnumerable<TestCaseData> RefusalCases()
    {
        yield return new TestCaseData(ExtractionRefusalReason.StaticSource, StaticSourceText, "S", new[] { "M" }, null, ExtractionErrorPolicy.rejectAll).SetName("StaticSource");
        yield return new TestCaseData(ExtractionRefusalReason.PrimaryConstructor, PrimaryConstructorSourceText, "S", new[] { "M" }, null, ExtractionErrorPolicy.rejectAll).SetName("PrimaryConstructor");
        yield return new TestCaseData(ExtractionRefusalReason.SeveralConstructors, SeveralConstructorsSourceText, "S", new[] { "M" }, null, ExtractionErrorPolicy.rejectAll).SetName("SeveralConstructors");
        yield return new TestCaseData(ExtractionRefusalReason.UnsupportedSourceShape, BaseListSourceText, "S", new[] { "M" }, null, ExtractionErrorPolicy.rejectAll).SetName("UnsupportedSourceShape");
        yield return new TestCaseData(ExtractionRefusalReason.TargetAlreadyExists, PlainSourceText, "S", new[] { "M" }, TargetDocumentText, ExtractionErrorPolicy.rejectAll).SetName("TargetAlreadyExists");
        yield return new TestCaseData(ExtractionRefusalReason.ListedMemberNotMethod, ListedPropertySourceText, "S", new[] { "Prop" }, null, ExtractionErrorPolicy.rejectAll).SetName("ListedMemberNotMethod");
        yield return new TestCaseData(ExtractionRefusalReason.UnsupportedMethodShape, IteratorSourceText, "S", new[] { "Items" }, null, ExtractionErrorPolicy.rejectAll).SetName("UnsupportedMethodShape");
        yield return new TestCaseData(ExtractionRefusalReason.WrapperFieldNameTaken, WrapperFieldTakenSourceText, "S", new[] { "M" }, null, ExtractionErrorPolicy.rejectAll).SetName("WrapperFieldNameTaken");
    }

    [TestCaseSource(nameof(RefusalCases))]
    public async Task Refusals_CarryTypedReason(ExtractionRefusalReason reason, string sourceText, string className, string[] methodNames, string? extraDocumentText, ExtractionErrorPolicy errorPolicy)
    {
        var files = extraDocumentText is null
            ? new[] { ("S.cs", sourceText) }
            : new[] { ("S.cs", sourceText), ("Other.cs", extraDocumentText) };
        using var workspace = InMemoryWorkspace.Create(files);
        var engine = new MemberExtractionEngine(workspace.Manager);

        var ex = await Assert.ThrowsAsync<ExtractionRefusedException>(async () =>
            await engine.ExtractAsync(new FilePathWrapper(workspace.PathOf("S.cs")), className, methodNames, "Target", errorPolicy, CancellationToken.None));

        Assert.That(ex!.Reason, Is.EqualTo(reason));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.TargetIneligible));
    }

    [Test]
    public async Task Extract_ClassNotFound_ThrowsNotFoundWithMissingTargetKind()
    {
        using var workspace = InMemoryWorkspace.Create(("S.cs", ClassNotFoundSourceText));
        var engine = new MemberExtractionEngine(workspace.Manager);

        var missing = await Assert.ThrowsAsync<ToolNotFoundException>(async () =>
            await engine.ExtractAsync(new FilePathWrapper(workspace.PathOf("S.cs")), "Missing", new[] { "M" }, "Target", ExtractionErrorPolicy.rejectAll, CancellationToken.None));

        Assert.That(missing!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class));
    }
}
