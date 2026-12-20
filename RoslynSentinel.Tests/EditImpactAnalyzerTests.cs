using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

/// <summary>
/// Fixture tests (no model) for <see cref="EditImpactAnalyzer"/>, built on the OrderPricingCalculator / OrderCheckout shape
/// from the 2026-11-09 10-chain evals: a single-file text edit renames <c>CalcDisc</c>, the compile gate then reports errors
/// in the untouched <c>OrderCheckout.cs</c>. The reports come from the real gate (<see cref="ValidationEngine"/>), not from
/// hand-built diagnostics.
/// </summary>
[TestFixture]
[Category("EditImpactAnalyzer")]
public class EditImpactAnalyzerTests
{
    private const string CalculatorFile = "OrderPricingCalculator.cs";
    private const string CheckoutFile = "OrderCheckout.cs";

    private const string Calculator = """
        namespace TestProj;

        public class OrderPricingCalculator
        {
            private readonly object _unrelatedField = new();

            public string DescribeOrder(int id, string label)
            {
                return $"Order {id}: {label}";
            }

            public decimal CalcDisc(decimal amount, decimal rate, bool isPreferredCustomer)
            {
                if (isPreferredCustomer)
                {
                    var discount = amount * rate * 1.1m;
                    return amount - discount;
                }

                var standardDiscount = amount * rate;
                return amount - standardDiscount;
            }
        }
        """;

    private const string Checkout = """
        namespace TestProj;

        public class OrderCheckout
        {
            private readonly OrderPricingCalculator _calculator = new();

            public decimal GetFinalPrice(decimal amount, decimal rate, bool isPreferredCustomer)
            {
                return _calculator.CalcDisc(amount, rate, isPreferredCustomer);
            }
        }
        """;

    // The analyzer ignores this predicate; it names no tool (the surface gating is EditNextStepRendererTests).
    private static Func<string, bool> Active(params string[] names) => name => names.Contains(name);

    private static readonly string[] ToolNames = ["RenameSymbol", "ChangeSignature", "MethodSignature", "ChangeAccessibility", "ReplaceSnippet", "DeleteFile"];

    /// <summary>The first line of the report: the primary change's diagnosis and options.</summary>
    private static string Lead(EditImpactResult result) => result.Text.Split('\n')[0].TrimEnd('\r');

    private static EditNextStep PrimaryFact(EditImpactResult result) => (EditNextStep)result.Facts[0];

    private static void AssertNamesNoTool(EditImpactResult result)
    {
        var prose = result.Verdicts!.Select(v => v.NextStep ?? string.Empty).Append(result.Text).ToList();
        foreach (var tool in ToolNames)
        {
            Assert.That(prose, Has.None.Contains(tool));
        }
    }

    private static Solution Baseline() => TestSolutionBuilder.CreateSolutionWithProject("TestProj",
        [(CalculatorFile, Calculator), (CheckoutFile, Checkout)]);

    /// <summary>Runs the real gate over the proposed texts, then the analyzer over its report.</summary>
    private static async Task<(EditImpactResult? Result, DiagnosticReport Report)> GateAndAnalyzeAsync(
        Dictionary<string, string> edits, Func<string, bool> isToolActive, IEnumerable<(string Path, string Text)>? baselineFiles = null)
    {
        var baseline = baselineFiles is null
            ? Baseline()
            : TestSolutionBuilder.CreateSolutionWithProject("TestProj", baselineFiles.ToArray());
        var changes = edits.ToDictionary(kv => (FilePathWrapper)kv.Key, kv => kv.Value);
        var report = await ValidationEngine.ValidateChangesAsync(baseline, changes);
        var result = await EditImpactAnalyzer.AnalyzeAsync(baseline, changes, report, isToolActive);
        return (result, report);
    }

    private static Dictionary<string, string> Texts(params (string Path, string Text)[] files)
        => files.ToDictionary(f => f.Path, f => f.Text, StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, string?> Single(string path, string text)
        => new Dictionary<string, string?> { [path] = text };

    // ---- the four cases from the first-slice spec ----

    [Test]
    public async Task SingleFileRename_LeadsWithTheDiagnosis_AndSetsTheRenameFact()
    {
        var renamed = Calculator.Replace("CalcDisc", "CalculateDiscountedTotal");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, renamed)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(report.IsError, Is.True, "the untouched caller must break, otherwise the fixture proves nothing");
        Assert.That(result, Is.Not.Null);
        Assert.That(Lead(result!), Does.StartWith("This edit renames CalcDisc"), "the diagnosis comes first");
        Assert.That(result!.Text, Does.Not.Contain("Next step:"));
        var fact = PrimaryFact(result);
        Assert.That((fact.Key, fact.OldName, fact.NewName, fact.UseFileCount), Is.EqualTo((EditNextStepKey.RenameBreaksUses, "CalcDisc", "CalculateDiscountedTotal", 1)));
        AssertNamesNoTool(result);
        Assert.That(result.Text, Does.Contain("CalcDisc").And.Contain("CalculateDiscountedTotal"));
        Assert.That(result.Text, Does.Contain("renamed CalcDisc -> CalculateDiscountedTotal"));
        Assert.That(result.Text, Does.Contain($"{CheckoutFile}:9"), "the caller's file and line");
        Assert.That(result.Text, Does.Contain("_calculator.CalcDisc(amount, rate, isPreferredCustomer)"), "the offending source line is quoted");
        Assert.That(result.Text.Split('\n').Length, Is.LessThanOrEqualTo(10));
        Assert.That(result.UnattributedDiagnostics, Is.Empty);
    }

    [Test]
    public async Task SingleFileRename_NextStepOffersOneCallForAllFiles_AndNamesNoTool()
    {
        var renamed = Calculator.Replace("CalcDisc", "CalculateDiscountedTotal");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, renamed)), Active());

        Assert.That(result, Is.Not.Null);
        Assert.That(Lead(result!), Does.Contain("one call that edits each affected file"));
        Assert.That(result!.Text, Does.Contain("renames CalcDisc to CalculateDiscountedTotal"), "the diff still names the rename");
        AssertNamesNoTool(result);
    }

    // Eval run 20261109-233953-684 T7: the next step pasted the placeholders `<projectName>` / `<docCommentId>`, the model
    // improvised an id without the parameter list and RenameSymbol answered "no longer resolves".
    [Test]
    public async Task RenameToNameAnotherFileDeclares_NamesTheDeclaringFileAndSuggestsNoRename()
    {
        var renamed = Calculator.Replace("OrderPricingCalculator", "OrderCheckout");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, renamed)), Active("RenameSymbol", "ReplaceSnippet", "DeleteFile"));

        Assert.That(report.IsError, Is.True, "the rename must be rejected, otherwise the fixture proves nothing");
        Assert.That(result, Is.Not.Null);
        Assert.That(Lead(result!), Does.Contain(CheckoutFile).And.Contain("already declared"));
        var fact = PrimaryFact(result!);
        Assert.That((fact.Key, fact.TakenInFile), Is.EqualTo((EditNextStepKey.RenameOntoTakenType, CheckoutFile)));
        AssertNamesNoTool(result!);
    }

    [Test]
    public async Task RenameMemberToExistingPropertyName_NamesTheDeclarationAndSuggestsNoRename()
    {
        const string rateCalculator = """
            namespace TestProj;

            public class OrderPricingCalculator
            {
                public decimal Rate { get; set; }

                public decimal Factor { get; set; }
            }
            """;
        const string rateCheckout = """
            namespace TestProj;

            public class OrderCheckout
            {
                public decimal Get(OrderPricingCalculator c) { return c.Rate; }
            }
            """;
        var baselineFiles = new[] { (CalculatorFile, rateCalculator), (CheckoutFile, rateCheckout) };
        var edited = rateCalculator.Replace("Rate", "Factor");

        // The diff cannot tell which of two identical declarations was renamed, so both are named.
        var factorLines = edited.Split('\n')
            .Select((line, index) => (line, number: index + 1))
            .Where(x => x.line.Contains("public decimal Factor"))
            .Select(x => x.number)
            .ToList();

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("RenameSymbol", "ReplaceSnippet", "DeleteFile"), baselineFiles);

        Assert.That(report.IsError, Is.True, "the duplicate and the broken caller must be reported, otherwise the fixture proves nothing");
        Assert.That(result, Is.Not.Null);
        Assert.That(factorLines, Has.Count.EqualTo(2), "both Factor declarations must be in the edited text");
        Assert.That(Lead(result!), Does.Contain("already declared in TestProj.OrderPricingCalculator"));
        foreach (var factorLine in factorLines)
        {
            Assert.That(Lead(result!), Does.Contain($"{CalculatorFile}:{factorLine}"));
        }
        Assert.That(PrimaryFact(result!).Key, Is.EqualTo(EditNextStepKey.RenameOntoTakenMember));
        AssertNamesNoTool(result!);
    }

    [Test]
    public async Task RenameMethodToLegalOverloadName_StillSuggestsRenameSymbol()
    {
        var overloaded = Calculator.Replace("CalcDisc", "Calc")
            .Replace("public string DescribeOrder", "public decimal Calc(decimal amount) { return amount; }\n\n        public string DescribeOrder");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, overloaded)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(report.IsError, Is.True, "the untouched caller must break, otherwise the fixture proves nothing");
        Assert.That(result, Is.Not.Null);
        Assert.That(Lead(result!), Does.Not.Contain("already declared"), "a legal overload is not a duplicate member");
        Assert.That(PrimaryFact(result!).Key, Is.EqualTo(EditNextStepKey.RenameBreaksUses));
    }

    [Test]
    public async Task RenameSuggestion_CarriesTheRealProjectNameAndDocCommentId_AndTheIdResolvesThroughTheWirePath()
    {
        var renamed = Calculator.Replace("CalcDisc", "CalculateDiscountedTotal");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, renamed)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        var fact = PrimaryFact(result!);
        Assert.That(fact.ProjectName, Is.EqualTo("TestProj"));
        Assert.That(fact.DocCommentId, Is.EqualTo("M:TestProj.OrderPricingCalculator.CalcDisc(System.Decimal,System.Decimal,System.Boolean)"));

        // The same path RenameSymbol uses: Symbols.ResolveFromWireAsync over the committed (unchanged) solution.
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(Baseline());
        var resolution = await workspaceManager.Symbols.ResolveFromWireAsync(fact.ProjectName!, fact.DocCommentId!, CancellationToken.None);
        Assert.That(resolution.Symbol, Is.Not.Null);
        Assert.That(resolution.Symbol!.Name, Is.EqualTo("CalcDisc"));
    }

    [Test]
    public async Task CorrectTwoFileBatch_PassesTheGate_AndProducesNoReport()
    {
        var edits = Texts(
            (CalculatorFile, Calculator.Replace("CalcDisc", "CalculateDiscountedTotal")),
            (CheckoutFile, Checkout.Replace("CalcDisc", "CalculateDiscountedTotal")));

        var (result, report) = await GateAndAnalyzeAsync(edits, Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(report.IsError, Is.False, "a rename applied to both files is a correct batch");
        Assert.That(result, Is.Null, "a correct batch must not be flagged for breaking its own callers");

        // The batch diff still sees the rename; it just has no unedited file left to blame.
        var diff = EditImpactAnalyzer.DiffSymbols(
            new Dictionary<string, string?> { [CalculatorFile] = Calculator, [CheckoutFile] = Checkout },
            edits.ToDictionary(kv => kv.Key, kv => (string?)kv.Value));
        Assert.That(diff.Single(c => c.Kind == SymbolChangeKind.Renamed).NewName, Is.EqualTo("CalculateDiscountedTotal"));
    }

    [Test]
    public async Task RemovedAndAddedWithDifferentParameterTypes_ReportsRemovedAndAdded_ClaimsNoRename()
    {
        var edited = Calculator.Replace(
            "public decimal CalcDisc(decimal amount, decimal rate, bool isPreferredCustomer)",
            "public decimal CalculateDiscountedTotal(double amount, double rate, bool isPreferredCustomer)")
            .Replace("var discount = amount * rate * 1.1m;", "var discount = (decimal)(amount * rate * 1.1);")
            .Replace("return amount - discount;", "return (decimal)amount - discount;")
            .Replace("var standardDiscount = amount * rate;", "var standardDiscount = (decimal)(amount * rate);")
            .Replace("return amount - standardDiscount;", "return (decimal)amount - standardDiscount;");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(report.IsError, Is.True);
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Text, Does.Contain("removed CalcDisc").And.Contain("added CalculateDiscountedTotal"));
        Assert.That(result.Text.ToLowerInvariant(), Does.Not.Contain("renam"), "different parameter types: no rename claim");
        Assert.That(result.Changes.Select(c => c.Kind), Does.Not.Contain(SymbolChangeKind.Renamed));
        Assert.That(Lead(result), Does.Contain("removes CalcDisc"));
        var fact = PrimaryFact(result);
        Assert.That((fact.Key, fact.OldName, fact.NewName), Is.EqualTo((EditNextStepKey.Removed, "CalcDisc", (string?)null)), "a rename would not fix a removal");
    }

    [Test]
    public async Task NameAndAccessibilityChangedTogether_IsARename_NextStepIsRenameSymbolThenChangeAccessibility()
    {
        // Same shape as the model's edit: rename plus public -> internal in one text edit.
        var edited = Calculator.Replace(
            "public decimal CalcDisc(decimal amount, decimal rate, bool isPreferredCustomer)",
            "internal decimal CalculateDiscountedTotal(decimal amount, decimal rate, bool isPreferredCustomer)");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("RenameSymbol", "ChangeAccessibility", "ReplaceSnippet"));

        Assert.That(report.IsError, Is.True);
        Assert.That(result, Is.Not.Null);
        var rename = result!.Changes.Single(c => c.Kind == SymbolChangeKind.Renamed);
        Assert.That((rename.OldName, rename.NewName, rename.NewAccessibility), Is.EqualTo(("CalcDisc", "CalculateDiscountedTotal", "internal")));
        Assert.That(result.Changes.Select(c => c.Kind), Does.Not.Contain(SymbolChangeKind.Removed));
        var fact = PrimaryFact(result);
        Assert.That((fact.Key, fact.NewName, fact.NewAccessibility), Is.EqualTo((EditNextStepKey.RenameBreaksUses, "CalculateDiscountedTotal", "internal")));
        Assert.That(Lead(result), Does.Contain("makes it internal"), "the accessibility change follows the rename");
        Assert.That(Lead(result), Does.Not.Contain("removes CalcDisc"));
        AssertNamesNoTool(result);
    }

    [Test]
    public void DiffSymbols_RenameWithAccessibilityParameterNameAndExtraHelper_IsStillARename()
    {
        // The extra added method has a different shape, so it does not make the pairing ambiguous.
        var diff = EditImpactAnalyzer.DiffSymbols(
            Single(CalculatorFile, "class C { public decimal CalcDisc(decimal a, decimal rate, bool b) => a; }"),
            Single(CalculatorFile, "class C { internal decimal CalculateDiscountedTotal(decimal a, decimal discountRate, bool b) => a; private decimal Raw(decimal a, decimal r) => a; }"));

        var rename = diff.Single(c => c.Kind == SymbolChangeKind.Renamed);
        Assert.That((rename.OldName, rename.NewName, rename.NewAccessibility), Is.EqualTo(("CalcDisc", "CalculateDiscountedTotal", "internal")));
        Assert.That(diff.Where(c => c.Kind == SymbolChangeKind.Added).Select(c => c.OldName), Is.EquivalentTo(new[] { "Raw" }));
    }

    [Test]
    public void DiffSymbols_NameAndAccessibilityAndParameterTypeChanged_IsNotARename()
    {
        var diff = EditImpactAnalyzer.DiffSymbols(
            Single(CalculatorFile, "class C { public decimal CalcDisc(decimal a) => a; }"),
            Single(CalculatorFile, "class C { internal decimal CalculateDiscountedTotal(double a) => 0; }"));

        Assert.That(diff.Select(c => c.Kind), Does.Not.Contain(SymbolChangeKind.Renamed));
        Assert.That(diff.Select(c => (c.Kind, c.OldName)), Is.EquivalentTo(new[]
        {
            (SymbolChangeKind.Removed, "CalcDisc"), (SymbolChangeKind.Added, "CalculateDiscountedTotal"),
        }));
    }

    // ---- the other attributed kinds from the spec table ----

    [Test]
    public async Task TypeRename_IsAttributedToCs0246_AndMembersOfTheRenamedTypeAreNotReportedAsRemoved()
    {
        var edited = Calculator.Replace("OrderPricingCalculator", "StandardOrderPricingCalculator");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        Assert.That(Lead(result!), Does.Contain("renames OrderPricingCalculator to StandardOrderPricingCalculator"));
        Assert.That((PrimaryFact(result!).Key, PrimaryFact(result!).OldName), Is.EqualTo((EditNextStepKey.RenameBreaksUses, "OrderPricingCalculator")));
        var renamed = result.Changes.Where(c => c.Kind == SymbolChangeKind.Renamed).ToList();
        Assert.That(renamed, Has.Count.EqualTo(1));
        Assert.That(renamed[0].DeclarationKind, Is.EqualTo("class"));
        Assert.That(result.Changes.Count, Is.EqualTo(1), "its members are the same members under the new type name");
    }

    // F2, eval run 20261112-151531-550 T6: one whole-file edit renames the class AND CalcDisc. The only compiler error is CS0246 on the class
    // (the call site's receiver no longer binds, so no CS1061 names CalcDisc); the redirect used to name only the class rename.
    private static string ClassAndMethodRenamed() => Calculator
        .Replace("OrderPricingCalculator", "StandardOrderPricingCalculator")
        .Replace("CalcDisc", "CalculateDiscountedTotal");

    [Test]
    public async Task ClassAndMethodRenamedInOneEdit_RedirectNamesBothRenamesWithOneCallEach()
    {
        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, ClassAndMethodRenamed())), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(report.Diagnostics.Where(d => d.Severity == "Error").Select(d => d.Id).Distinct(), Is.EquivalentTo(new[] { "CS0246" }),
            "the fixture only proves the case when the method rename is not reported by the compiler");
        Assert.That(result, Is.Not.Null);
        var nextStep = Lead(result!);
        var fact = PrimaryFact(result!);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(nextStep, Does.Contain("renames OrderPricingCalculator to StandardOrderPricingCalculator"));
            Assert.That(nextStep, Does.Contain("also renames CalcDisc to CalculateDiscountedTotal"));
            Assert.That(nextStep, Does.Contain("members before the type OrderPricingCalculator"));
            var also = fact.AlsoRenamed!.Single();
            Assert.That((also.OldName, also.NewName, also.ProjectName), Is.EqualTo(("CalcDisc", "CalculateDiscountedTotal", "TestProj")));
            Assert.That(also.DocCommentId, Does.StartWith("M:TestProj.OrderPricingCalculator.CalcDisc("));
            Assert.That(result!.Facts.Cast<EditNextStep>().Select(f => (f.Key, f.OldName)), Is.EqualTo(new[]
            {
                (EditNextStepKey.RenameBreaksUses, "OrderPricingCalculator"), (EditNextStepKey.Unverified, "CalcDisc"),
            }), "the primary change leads");
            AssertNamesNoTool(result!);
        }
    }

    [Test]
    public async Task MethodRenameBehindAClassRenameInTheSameEdit_IsUnverifiedNotValid()
    {
        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, ClassAndMethodRenamed())), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(result?.Verdicts, Is.Not.Null);
        var verdicts = result!.Verdicts!;
        var type = verdicts.Single(v => v.DeclarationKind == "class");
        var method = verdicts.Single(v => v.OldName == "CalcDisc");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(type.Verdict, Is.EqualTo("breaksUses"));
            Assert.That(method.Verdict, Is.EqualTo("unverified"));
            Assert.That(method.NextStep, Does.Contain("Uses of CalcDisc could not be checked").And.Contain("receiver type no longer binds"));
            Assert.That(method.BrokenUseCount, Is.EqualTo(0));
        }
    }

    [Test]
    public async Task SingleMethodRename_TextHasNoAlsoRenamesSentence_AndVerdictIsBreaksUsesNotUnverified()
    {
        var renamed = Calculator.Replace("CalcDisc", "CalculateDiscountedTotal");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, renamed)), Active("RenameSymbol", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(PrimaryFact(result!).AlsoRenamed, Is.Null);
            Assert.That(Lead(result!), Does.Not.Contain("also renames"));
            Assert.That(result.Verdicts!.Single(v => v.OldName == "CalcDisc").Verdict, Is.EqualTo("breaksUses"));
            Assert.That(result.Verdicts!.Any(v => v.Verdict == "unverified"), Is.False);
        }
    }

    [Test]
    public async Task ParameterAdded_IsAttributedToCs7036_AndPointsAtSignatureTools()
    {
        var edited = Calculator.Replace("bool isPreferredCustomer)", "bool isPreferredCustomer, int extra)");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("ChangeSignature", "MethodSignature", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Changes.Single(c => c.Kind == SymbolChangeKind.SignatureChanged).OldName, Is.EqualTo("CalcDisc"));
        var fact = PrimaryFact(result);
        Assert.That((fact.Key, fact.SignatureToolsFit, fact.OldName), Is.EqualTo((EditNextStepKey.SignatureParametersChanged, true, "CalcDisc")));
        Assert.That(Lead(result), Does.Contain("updates the callers").And.Contain("one call that edits each affected file"));
        AssertNamesNoTool(result);
    }

    // ChangeSignature only reorders/adds/removes and MethodSignature only adds/removes/views, so a retyped parameter gets facts and options instead.
    [Test]
    public async Task ParameterRetyped_NamesNoSignatureTool_StatesTheUseAndOffersEditFirstOrOneBatch()
    {
        var edited = Calculator.Replace("bool isPreferredCustomer", "int isPreferredCustomer");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("ChangeSignature", "MethodSignature", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        var verdict = result!.Verdicts!.Single(v => v.Kind == "signatureChanged");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Lead(result), Does.StartWith("This edit changes the signature of CalcDisc"));
            Assert.That(Lead(result), Does.Contain("CalcDisc(decimal,decimal,bool"), "the old signature is stated");
            Assert.That(Lead(result), Does.Contain("CalcDisc(decimal,decimal,int"), "the new signature is stated");
            Assert.That(Lead(result), Does.Contain($"{CheckoutFile}:"), "the use is located");
            Assert.That(Lead(result), Does.Not.Contain("in the edited file"));
            Assert.That(Lead(result), Does.Contain("Options: edit the declaration").And.Contain("make one call that edits"));
            Assert.That((PrimaryFact(result).Key, PrimaryFact(result).SignatureToolsFit), Is.EqualTo((EditNextStepKey.SignatureRetyped, false)));
            Assert.That(verdict.NextStep, Is.EqualTo(Lead(result)));
            AssertNamesNoTool(result);
        }
    }

    [Test]
    public async Task ParametersReordered_StillPointsAtTheSignatureTools()
    {
        var edited = Calculator.Replace("decimal amount, decimal rate, bool isPreferredCustomer)", "bool isPreferredCustomer, decimal amount, decimal rate)");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("ChangeSignature", "MethodSignature", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        var fact = PrimaryFact(result!);
        Assert.That((fact.Key, fact.SignatureToolsFit), Is.EqualTo((EditNextStepKey.SignatureParametersChanged, true)));
        AssertNamesNoTool(result!);
    }

    [Test]
    public async Task SignatureFact_CarriesTheFullPathOfTheDeclaringDocument()
    {
        var directory = Path.Combine(Path.GetTempPath(), "EditImpactAnalyzerTests");
        var calculatorPath = Path.Combine(directory, CalculatorFile);
        var baseline = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(directory, "TestProj.csproj"),
            [(CalculatorFile, Calculator, calculatorPath), (CheckoutFile, Checkout, Path.Combine(directory, CheckoutFile))]);
        var changes = new Dictionary<FilePathWrapper, string>
        {
            [calculatorPath] = Calculator.Replace("bool isPreferredCustomer)", "bool isPreferredCustomer, int extra)"),
        };
        var report = await ValidationEngine.ValidateChangesAsync(baseline, changes);

        var result = await EditImpactAnalyzer.AnalyzeAsync(baseline, changes, report, Active());

        Assert.That(result, Is.Not.Null);
        Assert.That(PrimaryFact(result!).DeclarationFile, Is.EqualTo(calculatorPath));
    }

    [Test]
    public async Task AccessibilityNarrowed_IsAttributedToCs0122_AndPointsAtChangeAccessibility()
    {
        var edited = Calculator.Replace("public decimal CalcDisc", "private decimal CalcDisc");

        var (result, _) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("ChangeAccessibility", "ReplaceSnippet"));

        Assert.That(result, Is.Not.Null);
        var change = result!.Changes.Single(c => c.Kind == SymbolChangeKind.AccessibilityChanged);
        Assert.That(change.AccessibilityNarrowed, Is.True);
        var fact = PrimaryFact(result);
        Assert.That((fact.Key, fact.OldAccessibilityOrSignature), Is.EqualTo((EditNextStepKey.AccessibilityChanged, "public")));
        AssertNamesNoTool(result);
    }

    // ---- no report ----

    [Test]
    public async Task ErrorsOnlyInTheEditedFile_ProduceNoReport()
    {
        var edited = Calculator.Replace("return amount - standardDiscount;", "return amount - missingName;");

        var (result, report) = await GateAndAnalyzeAsync(Texts((CalculatorFile, edited)), Active("RenameSymbol"));

        Assert.That(report.IsError, Is.True);
        Assert.That(result, Is.Null, "nothing in an unedited file to attribute; the caller keeps its existing text");
    }

    [Test]
    public async Task ErrorInUneditedFileWithNoMatchingDiffEntry_ProducesNoReport()
    {
        // The edit only adds a member; the caller's error names something the edit never touched.
        var baseline = Baseline();
        var changes = new Dictionary<FilePathWrapper, string>
        {
            [CalculatorFile] = Calculator.Replace(
                "private readonly object _unrelatedField = new();",
                "private readonly object _unrelatedField = new();\n    public int Added() => 1;"),
        };
        var unrelated = new DiagnosticReport(true, [new DiagnosticInfo("CS1061", "Error",
            "'OrderPricingCalculator' does not contain a definition for 'SomethingElse'", CheckoutFile, 9, 1, 9, 5)]);

        var result = await EditImpactAnalyzer.AnalyzeAsync(baseline, changes, unrelated, Active("RenameSymbol"));

        Assert.That(result, Is.Null);
    }

    // ---- the diff on its own ----

    [Test]
    public void DiffSymbols_TwoRemovedOneAdded_IsNotARename()
    {
        var before = Single(CalculatorFile, "namespace N; class C { void A() {} void B() {} }");
        var after = Single(CalculatorFile, "namespace N; class C { void X() {} }");

        var diff = EditImpactAnalyzer.DiffSymbols(before, after);

        Assert.That(diff.Select(c => (c.Kind, c.OldName)), Is.EquivalentTo(new[]
        {
            (SymbolChangeKind.Removed, "A"), (SymbolChangeKind.Removed, "B"), (SymbolChangeKind.Added, "X"),
        }));
    }

    [Test]
    public void DiffSymbols_OneRemovedOneAddedEqualSignature_IsARename()
    {
        var before = Single(CalculatorFile, "namespace N; class C { int F; void A(int x) {} }");
        var after = Single(CalculatorFile, "namespace N; class C { int F; void Renamed(int x) {} }");

        var diff = EditImpactAnalyzer.DiffSymbols(before, after);

        var change = diff.Single();
        Assert.That((change.Kind, change.OldName, change.NewName, change.DeclarationKind), Is.EqualTo((SymbolChangeKind.Renamed, "A", "Renamed", "method")));
    }

    [Test]
    public void DiffSymbols_SameNameDifferentReturnType_IsSignatureChanged()
    {
        var diff = EditImpactAnalyzer.DiffSymbols(
            Single(CalculatorFile, "class C { int Get() => 1; }"),
            Single(CalculatorFile, "class C { long Get() => 1; }"));

        Assert.That(diff.Single().Kind, Is.EqualTo(SymbolChangeKind.SignatureChanged));
    }

    [Test]
    public void DiffSymbols_BodyOnlyEditAndAccessibilityWidening_IsNotNarrowing()
    {
        var diff = EditImpactAnalyzer.DiffSymbols(
            Single(CalculatorFile, "class C { int Get() => 1; private int Hidden() => 1; }"),
            Single(CalculatorFile, "class C { int Get() => 2; public int Hidden() => 1; }"));

        var change = diff.Single();
        Assert.That(change.Kind, Is.EqualTo(SymbolChangeKind.AccessibilityChanged));
        Assert.That(change.AccessibilityNarrowed, Is.False);
    }

    [Test]
    public void DiffSymbols_MoveOfATypeToAnotherEditedFile_IsNoChange()
    {
        var diff = EditImpactAnalyzer.DiffSymbols(
            new Dictionary<string, string?> { ["A.cs"] = "namespace N; class C { void M() {} }", ["B.cs"] = "namespace N; class D {}" },
            new Dictionary<string, string?> { ["A.cs"] = "namespace N; class D {}", ["B.cs"] = "namespace N; class C { void M() {} }" });

        Assert.That(diff, Is.Empty);
    }
}
