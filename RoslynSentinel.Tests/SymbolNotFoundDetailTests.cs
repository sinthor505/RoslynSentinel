using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

/// <summary>
/// The shared symbol-candidate builder (<see cref="SymbolNotFoundDetail"/>): candidate lookup, container resolution, the
/// and the one entry point <see cref="SymbolNotFoundDetail.DescribeAsync"/> (typed facts). The OrderPricing
/// fixture declares CalcDisc, OrderCheckout and GetTotal on the static class OrderPricingCalculator and no ApplyLoyaltyBonus.
/// </summary>
[TestFixture]
[Category("WorkspaceTools")] // Not parallel: shares ToolCallHint's process-wide catalog with the other hint tests.
public class SymbolNotFoundDetailTests
{
    private const string ScopeDescription = "1 project(s), test projects excluded";
    private const string ProjectName = "TestProj";

    private static Solution BuildSolution(params (string Name, string Source)[] extra)
    {
        var files = new List<(string name, string content)> { (OrderPricingFixture.FileName, OrderPricingFixture.Source) };
        files.AddRange(extra.Select(e => (e.Name, e.Source)));
        return TestSolutionBuilder.CreateSolutionWithProject(ProjectName, files.ToArray());
    }

    private static IReadOnlyCollection<Project> Projects(Solution solution) => solution.Projects.ToList();

    // ── FindCandidatesAsync (lookup path) ─────────────────────────────────────

    [Test]
    public async Task FindCandidates_MisspeltMethod_ReturnsCalcDiscWithLocationAndDocCommentId()
    {
        var projects = Projects(BuildSolution());

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDsc", "method");

        Assert.That(candidates, Is.Not.Empty);
        var first = candidates[0];
        Assert.That(first.Name, Is.EqualTo("CalcDisc"));
        Assert.That(first.Kind, Is.EqualTo("method"));
        Assert.That(first.Container, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(first.FilePath, Does.EndWith(OrderPricingFixture.FileName));
        Assert.That(first.Line, Is.EqualTo(5));
        Assert.That(first.DocCommentId, Does.Contain("CalcDisc"));
        Assert.That(first.Distance, Is.EqualTo(1));
    }

    [Test]
    public async Task FindCandidates_MisspeltTypeName_ReportsNamespaceAsContainer()
    {
        var projects = Projects(BuildSolution());

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "OrderPricingCalculater", "type");

        Assert.That(candidates, Is.Not.Empty);
        Assert.That(candidates[0].Name, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(candidates[0].Kind, Is.EqualTo("type"));
        Assert.That(candidates[0].Container, Is.EqualTo("Fixture"));
    }

    [Test]
    public async Task FindCandidates_MisspeltPositionalRecordProperty_IsOffered()
    {
        var projects = Projects(BuildSolution(("Records.cs", "namespace Fixture; public record ScaffoldOutcome(string Diagnostics);")));

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "Diagnostic", "property");

        Assert.That(candidates, Is.Not.Empty);
        Assert.That(candidates[0].Name, Is.EqualTo("Diagnostics"));
        Assert.That(candidates[0].Kind, Is.EqualTo("property"));
        Assert.That(candidates[0].Container, Is.EqualTo("ScaffoldOutcome"));
    }

    [Test]
    public async Task FindCandidates_PropertyFieldAndEvent_AreOfferedWithTheirKinds()
    {
        // Candidate matching is strict (edit distance only), so each member is one edit from the wanted Widgetq.
        const string members = "namespace Fixture; public class Gadget { public int Widgets { get; set; } public int widgetx; public event System.Action? Widgett; }";
        var projects = Projects(BuildSolution(("Gadget.cs", members)));

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "Widgetq", "any", cap: 10);

        Assert.That(candidates.Select(c => (c.Name, c.Kind)), Does.Contain(("Widgets", "property")));
        Assert.That(candidates.Select(c => (c.Name, c.Kind)), Does.Contain(("widgetx", "field")));
        Assert.That(candidates.Select(c => (c.Name, c.Kind)), Does.Contain(("Widgett", "event")));
    }

    // Each wanted name is one edit from a compiler-generated name, so the skip (not the strict ranking) is what keeps it out.
    [TestCase("get_Widget")]
    [TestCase("set_Widget")]
    [TestCase("add_WidgetChange")]
    [TestCase("<Widgets>k__BackingFiel")]
    public async Task FindCandidates_CompilerGeneratedMembers_AreSkipped(string wanted)
    {
        // Auto-property backing fields, accessors and a field-like event's backing field are not user-declared symbols.
        const string members = "namespace Fixture; public class Gadget { public int Widgets { get; set; } public event System.Action? WidgetChanged; }";
        var projects = Projects(BuildSolution(("Gadget.cs", members)));

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, wanted, "any", cap: 20);

        Assert.That(candidates.Select(c => c.Name), Has.None.Contains("k__BackingField"));
        Assert.That(candidates.Select(c => c.Name), Has.None.StartWith("get_"));
        Assert.That(candidates.Select(c => c.Name), Has.None.StartWith("set_"));
        Assert.That(candidates.Select(c => c.Name), Has.None.StartWith("add_"));
    }

    [Test]
    public async Task FindCandidates_SameKindFirst_MethodOutranksNearerTypeForMethodKindAndNotForTypeOrAny()
    {
        // CalcDsk is 1 edit from the type CalcDisk and 2 from the method CalcDisc: the kind preference must beat the distance.
        var projects = Projects(BuildSolution(("CalcDisk.cs", "namespace Fixture; public class CalcDisk { }")));

        var forMethod = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDsk", "method");
        var forType = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDsk", "type");
        var forAny = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDsk", "any");

        Assert.That(forMethod[0].Name, Is.EqualTo("CalcDisc"));
        Assert.That(forMethod[0].Kind, Is.EqualTo("method"));
        Assert.That(forMethod[1].Name, Is.EqualTo("CalcDisk"));
        Assert.That(forType[0].Name, Is.EqualTo("CalcDisk"));
        Assert.That(forType[0].Kind, Is.EqualTo("type"));
        Assert.That(forAny[0].Name, Is.EqualTo("CalcDisk"));
    }

    [Test]
    public async Task FindCandidates_FourSimilarNames_DefaultCapIsThreeAndExplicitCapIsHonoured()
    {
        const string many = "namespace Fixture; public class Many { public void CalcDiscA() { } public void CalcDiscB() { } public void CalcDiscC() { } public void CalcDiscD() { } }";
        var projects = Projects(BuildSolution(("Many.cs", many)));

        var byDefault = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDisc", "method");
        var two = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDisc", "method", cap: 2);

        Assert.That(byDefault, Has.Count.EqualTo(3));
        Assert.That(two, Has.Count.EqualTo(2));
        Assert.That(byDefault[0].Name, Is.EqualTo("CalcDisc"));
        Assert.That(byDefault[0].Distance, Is.EqualTo(0));
    }

    [Test]
    public async Task FindCandidates_SharedPrefixOnlyNames_AreNotOffered_NearTypoStillRanksFirst()
    {
        // Owner decision (plan_not_found_error_orientation Risk 1): the solution-wide list is strict, so the shared 4-character prefix "Appl" is not similarity.
        const string others = "namespace Fixture; public class Others { public void ApplyDiscount() { } public void ApplyPercentage() { } }";
        var projects = Projects(BuildSolution(("Others.cs", others)));

        var prefixOnly = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "ApplyLoyaltyBonus", "method", cap: 10);
        var typo = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDsc", "method");

        Assert.That(prefixOnly, Is.Empty);
        Assert.That(typo[0].Name, Is.EqualTo("CalcDisc"));
    }

    [Test]
    public async Task FindCandidates_Overloads_AreListedOnce()
    {
        const string overloads = "namespace Fixture; public class Over { public void CalcDiscX(int a) { } public void CalcDiscX(string a) { } }";
        var projects = Projects(BuildSolution(("Over.cs", overloads)));

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, "CalcDiscX", "method", cap: 10);

        Assert.That(candidates.Count(c => c.Name == "CalcDiscX"), Is.EqualTo(1));
    }

    [TestCase("")]
    [TestCase("Ca")]
    public async Task FindCandidates_NameShorterThanThreeCharacters_ReturnsNothing(string wanted)
    {
        var projects = Projects(BuildSolution());

        var candidates = await SymbolNotFoundDetail.FindCandidatesAsync(projects, wanted, "any");

        Assert.That(candidates, Is.Empty);
    }

    // ── FindContainerFileAsync (container path) ───────────────────────────────

    [Test]
    public async Task FindContainerFile_OneTypeOfThatName_ReturnsItsFile()
    {
        var projects = Projects(BuildSolution());

        var file = await SymbolNotFoundDetail.FindContainerFileAsync(projects, "OrderPricingCalculator");
        var qualified = await SymbolNotFoundDetail.FindContainerFileAsync(projects, "Fixture.OrderPricingCalculator");

        Assert.That(file, Is.EqualTo(OrderPricingFixture.FileName));
        Assert.That(qualified, Is.EqualTo(OrderPricingFixture.FileName));
    }

    [Test]
    public async Task FindContainerFile_GenericArityIgnored()
    {
        var projects = Projects(BuildSolution(("Box.cs", "namespace Fixture; public class Box<T> { }")));

        var file = await SymbolNotFoundDetail.FindContainerFileAsync(projects, "Box<int>");

        Assert.That(file, Is.EqualTo("Box.cs"));
    }

    [Test]
    public async Task FindContainerFile_NoSuchType_OrWrongCase_ReturnsNull()
    {
        var projects = Projects(BuildSolution());

        Assert.That(await SymbolNotFoundDetail.FindContainerFileAsync(projects, "ShippingLabelPrinter"), Is.Null);
        Assert.That(await SymbolNotFoundDetail.FindContainerFileAsync(projects, "orderpricingcalculator"), Is.Null);
    }

    [Test]
    public async Task FindContainerFile_TwoSameNamedTypes_ReturnsNull()
    {
        var projects = Projects(BuildSolution(
            ("DupA.cs", "namespace A; public class Dup { }"),
            ("DupB.cs", "namespace B; public class Dup { }")));

        var file = await SymbolNotFoundDetail.FindContainerFileAsync(projects, "Dup");

        Assert.That(file, Is.Null);
    }

    [TestCase("Ns.Box<System.Int32>.Foo", "Ns.Box<System.Int32>", "Foo")]
    [TestCase("Box<A.B>", null, "Box<A.B>")]
    [TestCase("Holder.Run<A.B<C.D>>(int)", "Holder", "Run<A.B<C.D>>")]
    public void SplitQuery_IgnoresDotsInsideGenericArguments(string query, string? container, string name)
    {
        Assert.That(SymbolNotFoundDetail.SplitQuery(query), Is.EqualTo((container, name)));
    }

    // ── DescribeAsync (candidate and orientation facts) ───────────────────────

    [Test]
    // SIGNAL-GAP: DescribeAsync lists up to 10 exact-name ties and counts the rest in message text only; no typed row or omitted count.
    public async Task Describe_ManyExactNameTies_OffersThreeRetries()
    {
        var classes = "namespace Fixture;\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"public class Holder{i:D2} {{ public void Classify() {{ }} }}\n"));
        var projects = Projects(BuildSolution(("Ties.cs", classes)));

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "Classify", "method", ScopeDescription, ProjectName);
        var retries = result.Facts.OfType<RetryTargetHint>().ToList();

        Assert.That(retries, Has.Count.EqualTo(3), "only the first three listed candidates carry a retry");
        Assert.That(retries.Select(r => r.Selection.Name), Is.All.EqualTo("Classify"));
    }

    [Test]
    public async Task Describe_ContainingTypeGiven_RetryNamesTheContainer()
    {
        const string holder = "namespace Fixture; public class Holder { public void Classify() { } }";
        var projects = Projects(BuildSolution(("Holder.cs", holder)));

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "Classify", "method", ScopeDescription, ProjectName, containingType: "Holder");

        Assert.That(result.Facts.OfType<RetryTargetHint>().First().Selection.ContainerName, Is.EqualTo("Holder"));
    }

    [Test]
    public async Task Describe_CandidateInContainerFile_OfferedFirst()
    {
        const string others = "namespace Fixture; public class Alpha { public void Classify() { } } public class Beta { public void Classify() { } }";
        const string holder = "namespace Fixture; public class Holder { public void Classify() { } }";
        var projects = Projects(BuildSolution(("Others.cs", others), ("Holder.cs", holder)));

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "Holder.Classify", "method", ScopeDescription, ProjectName);
        var first = result.Facts.OfType<RetryTargetHint>().First();

        Assert.That(first.Selection.ContainerName, Is.EqualTo("Holder"));
        Assert.That(first.Selection.FilePath, Is.EqualTo("Holder.cs"));
    }

    [Test]
    public async Task Describe_OnlySharedPrefixNamesExist_OffersNoRetry()
    {
        const string others = "namespace Fixture; public class Others { public void ApplyDiscount() { } public void ApplyPercentage() { } }";
        var projects = Projects(BuildSolution(("Others.cs", others)));

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);

        Assert.That(result.Facts.Single(), Is.EqualTo(new SymbolListHint("method", ProjectName)));
    }

    [Test]
    public async Task Describe_NoSimilarNameWithUnknownContainer_FallsBackToTheSymbolList()
    {
        var projects = Projects(BuildSolution());

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "ShippingLabelPrinter.ApplyLoyaltyBonus(decimal)", "method", ScopeDescription, null);

        Assert.That(result.Facts.Single(), Is.EqualTo(new SymbolListHint("method", null)));
    }

    private const string CalcDiscId = "M:Fixture.OrderPricingCalculator.CalcDisc(System.Decimal,System.Decimal)";

    [TestCase("method", "method")]
    [TestCase("property", "property")]
    [TestCase("field", "field")]
    [TestCase("type", "all")]
    [TestCase("event", "all")]
    [TestCase("any", "all")]
    public async Task Describe_NoSimilarName_SymbolKindMapsOntoAListKind(string symbolKind, string expectedListKind)
    {
        var projects = Projects(BuildSolution());

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "ApplyLoyaltyBonus", symbolKind, ScopeDescription, null);

        Assert.That(result.Facts.Single(), Is.EqualTo(new SymbolListHint(expectedListKind, null)));
    }

    // ── DescribeAsync (typed facts; Step 4 of plan_navigation_typed_facts) ────

    [Test]
    public async Task Describe_SimilarNames_ReportsRetryTargets()
    {
        var projects = Projects(BuildSolution());
        const string failedId = "M:Fixture.OrderPricingCalculator.CalcDsc";

        var withFailedId = await SymbolNotFoundDetail.DescribeAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, failedId: failedId);
        var retry = withFailedId.Facts.OfType<RetryTargetHint>().ToList();

        Assert.That(withFailedId.Facts.All(f => f is RetryTargetHint), Is.True);
        Assert.That(retry, Is.Not.Empty);
        Assert.That(retry, Has.Count.LessThanOrEqualTo(3));
        Assert.That(retry[0].Selection.Name, Is.EqualTo("CalcDisc"));
        Assert.That(retry[0].Selection.ContainerName, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(retry[0].Selection.FilePath, Does.EndWith(OrderPricingFixture.FileName));
        Assert.That(retry[0].FailedValue, Is.EqualTo(failedId));
        Assert.That(retry[0].CorrectedValue, Is.EqualTo(CalcDiscId));

        var withoutFailedId = await SymbolNotFoundDetail.DescribeAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName);
        var plain = withoutFailedId.Facts.OfType<RetryTargetHint>().First();

        Assert.That(plain.Selection.Name, Is.EqualTo("CalcDisc"));
        Assert.That(plain.FailedValue, Is.Null);
        Assert.That(plain.CorrectedValue, Is.Null);
    }

    [Test]
    public async Task Describe_NoSimilarName_ReportsFileOrList()
    {
        var projects = Projects(BuildSolution());

        var withContainer = await SymbolNotFoundDetail.DescribeAsync(projects, "OrderPricingCalculator.ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);
        var withoutContainer = await SymbolNotFoundDetail.DescribeAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);

        Assert.That(withContainer.Facts.Single(), Is.EqualTo(new DeclarationNotFoundHint(DeclarationNotFoundHintKey.NoSimilarName, OrderPricingFixture.FileName)));
        Assert.That(withoutContainer.Facts.Single(), Is.EqualTo(new SymbolListHint("method", ProjectName)));
    }

    [Test]
    public async Task Describe_CurrentWorkspaceWholeSolution_ReportsNoNextStep()
    {
        var projects = Projects(BuildSolution());
        SetWorkspaceCurrent(true);

        var wholeSolution = await SymbolNotFoundDetail.DescribeAsync(projects, "OrderPricingCalculator.ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName, wholeSolution: true);
        var narrowed = await SymbolNotFoundDetail.DescribeAsync(projects, "OrderPricingCalculator.ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName, wholeSolution: false);

        Assert.That(wholeSolution.Facts, Is.Empty);
        Assert.That(narrowed.Facts, Is.Not.Empty, "the same miss without the whole-solution claim keeps its orientation fact");
    }

    // ── Arm H (plan_error_policy_pointer Step 11g): current workspace + whole-solution search ─────────────

    // The ambient ToolCallContext is an AsyncLocal that other tests may set, so it is always cleared afterwards.
    [TearDown]
    public void ClearToolCallContext() => OperationContext.Set(null);

    private static void SetWorkspaceCurrent(bool? workspaceCurrent, EditEffectIndex? index = null, string? missingTerm = null, string? sessionId = null)
    {
        OperationContext.Set(workspaceCurrent is null && index is null
            ? null
            : new OperationContext("agent-1", null, "LocateSymbol", null, 0) { WorkspaceCurrent = workspaceCurrent, EditEffects = index, MissingTerm = missingTerm, SessionId = sessionId });
    }

    [TestCase(false)]
    [TestCase(null)]
    public async Task Describe_WorkspaceStaleOrUnknownEvenWhenWholeSolution_KeepsTheOrientationFact(bool? workspaceCurrent)
    {
        var projects = Projects(BuildSolution());
        SetWorkspaceCurrent(workspaceCurrent);

        var result = await SymbolNotFoundDetail.DescribeAsync(projects, "FormatInvoiceTotal", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(result.Facts.Single(), Is.EqualTo(new SymbolListHint("method", ProjectName)));
    }

    [Test]
    public async Task Describe_WorkspaceCurrentWithCandidates_KeepsTheRetryFacts()
    {
        var projects = Projects(BuildSolution());
        OperationContext.Set(null);
        var today = await SymbolNotFoundDetail.DescribeAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        SetWorkspaceCurrent(true);
        var current = await SymbolNotFoundDetail.DescribeAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(current.Facts, Is.Not.Empty);
        Assert.That(current.Facts, Is.EqualTo(today.Facts));
    }

    [Test]
    public async Task Describe_WorkspaceCurrentWithARecordedRename_SetsHasEditEffectFact()
    {
        var index = new EditEffectIndex();
        var writer = new OperationContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
        writer.AssignOperationId("a76e9f1c");
        writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.Bar", "M:N.Foo.Bar", "Bar", "Baz", null, "Foo.cs");
        writer.CommitPendingEffects(index);
        SetWorkspaceCurrent(true, index, missingTerm: "Bar", sessionId: "s1");

        await SymbolNotFoundDetail.DescribeAsync(Projects(BuildSolution()), "Bar", "method", ScopeDescription, null, wholeSolution: true);

        Assert.That(OperationContext.Current!.HasEditEffectFact, Is.True);
    }
}
