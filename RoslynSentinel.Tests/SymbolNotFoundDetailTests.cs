using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

/// <summary>
/// The shared symbol-candidate builder (<see cref="SymbolNotFoundDetail"/>): candidate lookup, container resolution, the
/// two renderers, and the one entry point <see cref="SymbolNotFoundDetail.BuildAsync"/> (builder path). The OrderPricing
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

    // ── BuildAsync (builder path) ─────────────────────────────────────────────

    [Test]
    public async Task BuildAsync_MisspeltMethod_NamesCandidateFileAndPrefilledSearchCall()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(text, Does.Contain("Symbol 'CalcDsc' (method) was not found in " + ScopeDescription));
        Assert.That(text, Does.Contain("Did you mean one of these?"));
        Assert.That(text, Does.Contain("CalcDisc (method) in OrderPricingCalculator, " + OrderPricingFixture.FileName));
        Assert.That(text, Does.Contain(ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "CalcDisc"), ("containerName", "OrderPricingCalculator"), ("filePath", OrderPricingFixture.FileName))));
        Assert.That(text, Does.Contain("does not exist in this solution"));
        Assert.That(text, Does.Not.Contain("tell the user"));
        Assert.That(text, Does.Not.Contain("You MUST"));
    }

    [Test]
    public async Task BuildAsync_ManyExactNameTies_ListsUpToTenAndCountsTheRest()
    {
        var classes = "namespace Fixture;\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"public class Holder{i:D2} {{ public void Classify() {{ }} }}\n"));
        var projects = Projects(BuildSolution(("Ties.cs", classes)));

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "Classify", "method", ScopeDescription, ProjectName);

        Assert.That(text.Split('\n').Count(line => line.StartsWith("  - Classify (method)", StringComparison.Ordinal)), Is.EqualTo(10));
        Assert.That(text, Does.Contain("(+2 more not listed)"));
        Assert.That(text, Does.Contain("'Classify' is declared in:"));
        Assert.That(text.Split(" -> ").Length - 1, Is.EqualTo(3), "only the first three listed candidates carry a call");
        Assert.That(text, Does.Not.Contain("does not exist in this solution"));
    }

    [Test]
    public async Task BuildAsync_ContainingTypeGiven_HeaderNamesTypeAndRetryCarriesContainingType()
    {
        const string holder = "namespace Fixture; public class Holder { public void Classify() { } }";
        var projects = Projects(BuildSolution(("Holder.cs", holder)));

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "Classify", "method", ScopeDescription, ProjectName, containingType: "Holder");

        Assert.That(text, Does.Contain("Symbol 'Classify' (method) in type 'Holder' was not found in " + ScopeDescription));
        Assert.That(text, Does.Contain("containerName:"));
    }

    [Test]
    public async Task BuildAsync_CandidateInContainerFile_ListedFirst()
    {
        const string others = "namespace Fixture; public class Alpha { public void Classify() { } } public class Beta { public void Classify() { } }";
        const string holder = "namespace Fixture; public class Holder { public void Classify() { } }";
        var projects = Projects(BuildSolution(("Others.cs", others), ("Holder.cs", holder)));

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "Holder.Classify", "method", ScopeDescription, ProjectName);

        Assert.That(text.Split('\n')[1], Does.StartWith("  - Classify (method) in Holder"));
    }

    [Test]
    public async Task BuildAsync_WholeSolutionNearNamesOnly_KeepsAbsenceSentence()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(text, Does.Contain("Did you mean one of these?"));
        Assert.That(text, Does.Contain("does not exist in this solution"));
    }

    [Test]
    public async Task BuildAsync_OnlySharedPrefixNamesExist_SaysNoSymbolHasASimilarName()
    {
        const string others = "namespace Fixture; public class Others { public void ApplyDiscount() { } public void ApplyPercentage() { } }";
        var projects = Projects(BuildSolution(("Others.cs", others)));

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);

        Assert.That(text, Does.Contain("No symbol in the solution has a similar name"));
        Assert.That(text, Does.Not.Contain("Did you mean"));
        Assert.That(text, Does.Not.Contain("ApplyDiscount"));
        Assert.That(text, Does.Not.Contain("ApplyPercentage"));
    }

    [Test]
    public async Task BuildAsync_NoSimilarNameNoContainer_PointsAtListAllAndSaysItDoesNotExist()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);

        Assert.That(text, Does.Contain(ScopeDescription));
        Assert.That(text, Does.Contain("No symbol"));
        Assert.That(text, Does.Contain("similar name"));
        var listAll = ToolCallHint.Call("ListAll", ("kind", "method"), ("projectName", ProjectName));
        Assert.That(text, Does.Contain(listAll));
        Assert.That(listAll, Does.Contain("kind: method"));
        Assert.That(listAll, Does.Contain("projectName: \"" + ProjectName + "\""));
        Assert.That(text, Does.Contain("does not exist"));
        Assert.That(text, Does.Contain("If it is not in that list, the symbol does not exist in this solution."));
        Assert.That(text, Does.Not.Contain("tell the user"));
        Assert.That(text, Does.Not.Contain("exactMatch"));
        Assert.That(text, Does.Not.Contain("MUST"));
        Assert.That(text, Does.Not.Contain("GetFileOutline"));
    }

    [Test]
    public async Task BuildAsync_NoSimilarNameWithResolvingContainer_PointsAtGetFileOutlineOfTheContainerFile()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "OrderPricingCalculator.ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName);

        Assert.That(text, Does.Contain("Symbol 'ApplyLoyaltyBonus' (method)"));
        Assert.That(text, Does.Contain(ToolCallHint.Call("GetFileOutline", ("filePath", OrderPricingFixture.FileName))));
        Assert.That(text, Does.Not.Contain("ListAll"));
        Assert.That(text, Does.Contain("does not exist"));
    }

    [Test]
    public async Task BuildAsync_NoSimilarNameWithUnknownContainer_FallsBackToListAll()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "ShippingLabelPrinter.ApplyLoyaltyBonus(decimal)", "method", ScopeDescription, null);

        Assert.That(text, Does.Contain("Symbol 'ApplyLoyaltyBonus' (method)"));
        Assert.That(text, Does.Contain(ToolCallHint.Call("ListAll", ("kind", "method"))));
        Assert.That(text, Does.Not.Contain("projectName"));
        Assert.That(text, Does.Not.Contain("GetFileOutline"));
    }

    [Test]
    public async Task BuildAsync_CallerSuppliedNextCall_ReplacesTheSearchCallAndRunsOnlyWhenCandidatesAreRendered()
    {
        var projects = Projects(BuildSolution());
        var invocations = 0;
        string NextCall(SymbolCandidate c)
        {
            invocations++;
            return $"Rename(symbol: \"{c.DocCommentId}\")";
        }

        var withCandidate = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, nextCall: NextCall);
        var invokedForCandidates = invocations;
        var withoutCandidate = await SymbolNotFoundDetail.BuildAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName, nextCall: NextCall);

        Assert.That(withCandidate, Does.Contain("-> Rename(symbol: \"M:Fixture.OrderPricingCalculator.CalcDisc"));
        Assert.That(withCandidate, Does.Not.Contain("Search("));
        Assert.That(invokedForCandidates, Is.EqualTo(1));
        Assert.That(invocations, Is.EqualTo(1), "a no-candidate message must not build a candidate next call");
        Assert.That(withoutCandidate, Does.Contain("No symbol"));
    }

    private const string CalcDiscId = "M:Fixture.OrderPricingCalculator.CalcDisc(System.Decimal,System.Decimal)";

    [Test]
    public async Task BuildAsync_RetryCall_StatesTheCandidateIdAndUsesTheRetryCallInsteadOfSearch()
    {
        var projects = Projects(BuildSolution());
        var received = new List<string>();
        string? Retry(string id)
        {
            received.Add(id);
            return $"Tool(docCommentId: \"{id}\", other: \"kept\")";
        }

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, retryCall: Retry);

        Assert.That(text, Does.Contain($"CalcDisc (method) in OrderPricingCalculator, {OrderPricingFixture.FileName}, docCommentId '{CalcDiscId}' -> Tool(docCommentId: \"{CalcDiscId}\", other: \"kept\")"));
        Assert.That(text, Does.Not.Contain("Search("));
        Assert.That(received, Is.EqualTo(new[] { CalcDiscId }));
    }

    [Test]
    public async Task BuildAsync_RetryCallReturnsNull_StatesTheIdAndKeepsTheNeutralSearchCall()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, retryCall: _ => null);

        Assert.That(text, Does.Contain($"docCommentId '{CalcDiscId}'"));
        Assert.That(text, Does.Contain(ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "CalcDisc"), ("containerName", "OrderPricingCalculator"), ("filePath", OrderPricingFixture.FileName))));
    }

    [Test]
    public async Task BuildAsync_NoRetryCall_OutputHasNoDocCommentIdFact()
    {
        var projects = Projects(BuildSolution());

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName);

        Assert.That(text, Does.Not.Contain("docCommentId"));
    }

    [Test]
    public async Task BuildAsync_RetryCall_NoCandidate_NeverInvokesTheDelegate()
    {
        var projects = Projects(BuildSolution());
        var invocations = 0;

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName,
            retryCall: _ => { invocations++; return "Tool()"; });

        Assert.That(invocations, Is.EqualTo(0), "the retry call is built only when a candidate is rendered");
        Assert.That(text, Does.Contain("No symbol"));
        Assert.That(text, Does.Not.Contain("docCommentId"));
    }

    [Test]
    public void RenderCandidates_RetryCall_CandidateWithoutIdKeepsTheNeutralCallAndExplicitNextCallWins()
    {
        IReadOnlyList<SymbolCandidate> candidates = [new SymbolCandidate("CalcDisc", "method", "OrderPricingCalculator", "Calc.cs", 3, null, 1)];

        var withoutId = SymbolNotFoundDetail.RenderCandidates("CalcDsc", "method", ScopeDescription, candidates, retryCall: _ => "Tool()");
        var withNextCall = SymbolNotFoundDetail.RenderCandidates("CalcDsc", "method", ScopeDescription,
            [candidates[0] with { DocCommentId = CalcDiscId }], nextCall: _ => "Next()", retryCall: _ => "Tool()");

        Assert.That(withoutId, Does.Not.Contain("docCommentId"), "a candidate without an id has no id to state");
        Assert.That(withoutId, Does.Not.Contain("Tool()"));
        Assert.That(withoutId, Does.Contain("-> " + ToolCallHint.Call("Search", ("mode", "symbol"), ("query", "CalcDisc"), ("containerName", "OrderPricingCalculator"), ("filePath", "Calc.cs"))));
        Assert.That(withNextCall, Does.Contain("-> Next()"));
        Assert.That(withNextCall, Does.Not.Contain("Tool()"));
    }

    // ── Renderers (builder path, hand-made candidates) ────────────────────────

    [Test]
    public void RenderCandidates_CandidateWithoutContainerOrFile_ListsNameAndKindOnly()
    {
        IReadOnlyList<SymbolCandidate> candidates = [new SymbolCandidate("CalcDisc", "method", null, null, null, null, 1)];

        var text = SymbolNotFoundDetail.RenderCandidates("CalcDsc", "method", ScopeDescription, candidates, name => name != "Search");

        Assert.That(text, Does.Contain("\n  - CalcDisc (method)\n"));
        Assert.That(text, Does.Not.Contain("(method) in"));
    }

    [TestCase("method", "method")]
    [TestCase("property", "property")]
    [TestCase("field", "field")]
    [TestCase("type", "all")]
    [TestCase("event", "all")]
    [TestCase("any", "all")]
    public void RenderNoCandidates_SymbolKind_MapsOntoAListAllKind(string symbolKind, string expectedListAllKind)
    {
        var text = SymbolNotFoundDetail.RenderNoCandidates("Missing", symbolKind, ScopeDescription, null, null);

        Assert.That(text, Does.Contain(ToolCallHint.Call("ListAll", ("kind", expectedListAllKind))));
        Assert.That(text, Does.Contain("kind: " + expectedListAllKind));
    }

    [Test]
    public void RenderNoCandidates_OrientationFileNamed_PrefersGetFileOutlineOverListAll()
    {
        var text = SymbolNotFoundDetail.RenderNoCandidates("Missing", "method", ScopeDescription, "Some/File.cs", ProjectName);

        Assert.That(text, Does.Contain("To see what exists in the file you named, call " + ToolCallHint.Call("GetFileOutline", ("filePath", "Some/File.cs"))));
        Assert.That(text, Does.Not.Contain("ListAll"));
        Assert.That(text, Does.EndWith("If it is not there, the symbol does not exist in this solution."));
        Assert.That(text, Does.Not.Contain("tell the user"));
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
    public void ClearToolCallContext() => ToolCallContext.Set(null);

    private static void SetWorkspaceCurrent(bool? workspaceCurrent, EditEffectIndex? index = null, string? missingTerm = null, string? sessionId = null)
    {
        ToolCallContext.Set(workspaceCurrent is null && index is null
            ? null
            : new ToolCallContext("agent-1", null, "LocateSymbol", null, 0) { WorkspaceCurrent = workspaceCurrent, EditEffects = index, MissingTerm = missingTerm, SessionId = sessionId });
    }

    private const string ArmHLead = "Your tool call was well-formed, but symbol `FormatInvoiceTotal` does not exist in the solution. ";

    [Test]
    public void RenderNoCandidates_WorkspaceCurrentAndWholeSolution_LeadsWithTheFactAndDropsTheOffer()
    {
        SetWorkspaceCurrent(true);

        var text = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", "40 project(s), test projects included", "Some/File.cs", ProjectName, wholeSolution: true);

        Assert.That(text, Is.EqualTo(ArmHLead + "Searched 40 project(s), test projects included (symbol kind: method); no symbol in the solution has a similar name."));
        Assert.That(text, Does.Not.Contain("ListAll"));
        Assert.That(text, Does.Not.Contain("GetFileOutline"));
        Assert.That(text, Does.Not.Contain("does not exist in this solution"));
        Assert.That(text, Does.Not.Contain("Symbol 'FormatInvoiceTotal'"));
    }

    [Test]
    public void RenderNoCandidates_WorkspaceCurrentButNarrowedSearch_KeepsTodaysText()
    {
        ToolCallContext.Set(null);
        var today = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", ScopeDescription, null, ProjectName);

        SetWorkspaceCurrent(true);
        var narrowed = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", ScopeDescription, null, ProjectName, wholeSolution: false);

        Assert.That(narrowed, Is.EqualTo(today));
        Assert.That(narrowed, Does.Contain("If it is not in that list, the symbol does not exist in this solution."));
    }

    [Test]
    public void RenderNoCandidates_WorkspaceStaleOrUnknownEvenWhenWholeSolution_KeepsTodaysText()
    {
        ToolCallContext.Set(null);
        var today = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", ScopeDescription, null, ProjectName);

        SetWorkspaceCurrent(false);
        var stale = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", ScopeDescription, null, ProjectName, wholeSolution: true);
        ToolCallContext.Set(null);
        var unknown = SymbolNotFoundDetail.RenderNoCandidates("FormatInvoiceTotal", "method", ScopeDescription, null, ProjectName, wholeSolution: true);

        Assert.That(stale, Is.EqualTo(today));
        Assert.That(unknown, Is.EqualTo(today));
    }

    [Test]
    public async Task BuildAsync_WorkspaceCurrentWholeSolutionWithResolvingContainer_LeadsWithTheFactAndDropsGetFileOutline()
    {
        var projects = Projects(BuildSolution());
        SetWorkspaceCurrent(true);

        var text = await SymbolNotFoundDetail.BuildAsync(projects, "OrderPricingCalculator.ApplyLoyaltyBonus", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(text, Does.StartWith("Your tool call was well-formed, but symbol `ApplyLoyaltyBonus` does not exist in the solution. Searched " + ScopeDescription));
        Assert.That(text, Does.Not.Contain("GetFileOutline"));
        Assert.That(text, Does.Not.Contain("ListAll"));
    }

    [Test]
    public async Task BuildAsync_WorkspaceCurrentWithCandidates_KeepsTheCandidateText()
    {
        var projects = Projects(BuildSolution());
        ToolCallContext.Set(null);
        var today = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        SetWorkspaceCurrent(true);
        var current = await SymbolNotFoundDetail.BuildAsync(projects, "CalcDsc", "method", ScopeDescription, ProjectName, wholeSolution: true);

        Assert.That(current, Is.EqualTo(today));
    }

    [Test]
    public void RenderNoCandidates_WorkspaceCurrentWithARecordedRename_KeepsTheEditEffectFact()
    {
        var index = new EditEffectIndex();
        var writer = new ToolCallContext("agent-1", null, "RenameSymbol", "rename", 0) { SessionId = "s1" };
        writer.AssignToolCallId("a76e9f1c");
        writer.RecordEffect(EditEffectKind.Renamed, "N.Foo.Bar", "M:N.Foo.Bar", "Bar", "Baz", null, "Foo.cs");
        writer.CommitPendingEffects(index);
        SetWorkspaceCurrent(true, index, missingTerm: "Bar", sessionId: "s1");

        var text = SymbolNotFoundDetail.RenderNoCandidates("Bar", "method", ScopeDescription, null, null, wholeSolution: true);

        Assert.That(text, Does.StartWith("Your tool call was well-formed, but symbol `Bar` does not exist in the solution. Searched "));
        Assert.That(text, Does.Contain("no symbol in the solution has a similar name. Call `a76e9f1c` (`RenameSymbol`, this agent, "));
        Assert.That(text, Does.EndWith(" ago) renamed `N.Foo.Bar` to `N.Foo.Baz`."));
        Assert.That(ToolCallContext.Current!.HasEditEffectFact, Is.True);
    }
}
