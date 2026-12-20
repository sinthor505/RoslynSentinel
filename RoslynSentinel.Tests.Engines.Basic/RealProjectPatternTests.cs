using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Battery #2 -> Tests using realistic code patterns from a real .NET microservices project
/// across 4 services (InventoryService, ShoppingService, RecipeService, MealPlanningService).
///
/// Files targeted:
///   1.  InventoryService/Data/InventoryRepository.cs
///   2.  InventoryService/Services/LowStockMonitorWorker.cs      [duplicate using]
///   3.  InventoryService/Services/InventoryItemService.cs        [TimeSpan constants]
///   4.  ShoppingService/Data/ShoppingRepository.Lists.cs
///   5.  ShoppingService/Services/ShoppingOptimizationService.cs  [foreach, switch]
///   6.  RecipeService/Data/RecipeRepository.cs
///   7.  RecipeService/Services/AllergenDetectionService.cs       [foreach + add]
///   8.  MealPlanningService/Data/MealPlanningRepository.cs
///   9.  MealPlanningService/Services/MealSuggestionService.cs    [internal static class]
///  10.  MealPlanningService/Services/NutritionSummaryService.cs  [sealed+init props, string.Format]
///
/// Each test documents the specific ExpressRecipe pattern it exercises and
/// verifies that the augmented tool handles it correctly.
/// </summary>
[TestFixture]
[Category("MsAugmentResult")] // sentinel:auto-category
[Category("MsToolAugmentEngine")] // sentinel:auto-category
public class RealProjectPatternTests
{
    private IWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        // Real manager required: SortAndDeduplicateUsingsAsync(writeToFile: true) tests in this
        // file go through ApplyProposedChangesAsync, which FakeWorkspaceManager intentionally
        // leaves unimplemented (real disk writes + drift detection, not worth faking faithfully).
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
    // 6. ExtractMethodSafeAsync -> Patterns from ShoppingOptimizationService.cs
    //    and InventoryItemService.cs
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Pattern from ShoppingOptimizationService: extract validation block with early return")]
    public async Task ExtractMethod_ValidationWithEarlyReturn_ExtractsCorrectly()
    {
        // Pattern: guard clause / early return -> common in service methods
        const string source = @"
using System.Collections.Generic;
public class Optimizer
{
    public string Optimize(List<string> items)
    {
        if (items.Count == 0)
        {
            return ""empty"";
        }
        return ""processed"";
    }
}";
        SetSource(source, "Optimizer.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "Optimizer.cs", "ValidateItems", "if (items.Count == 0)");

        // Guard clauses often can't be extracted cleanly -> accept either success or descriptive failure
        Assert.That(result.IsError, Is.False, "Validation early-return extraction must succeed");
        Assert.That(result.Error, Is.Null);
        if (result.IsError)
        {
            Assert.That(result.Error, Is.Not.Null.And.Not.Empty,
                "Failure must have a descriptive error message");
        }
    }

    [Test]
    [Description("Pattern from InventoryItemService: extract cache lookup logic (async Task<T> return)")]
    public async Task ExtractMethod_AsyncCacheLogic_ExtractedWithCorrectReturnType()
    {
        // Simplified version of the GetUserInventoryAsync cache pattern
        const string source = @"
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
public class InventoryService
{
    public async Task<List<string>> GetItemsAsync(Guid userId)
    {
        var items = await FetchFromDbAsync(userId);
        return items;
    }
    private async Task<List<string>> FetchFromDbAsync(Guid userId)
        => new List<string>();
}";
        SetSource(source, "InventoryService.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "InventoryService.cs", "FetchItems", "var items = await FetchFromDbAsync(userId)");

        Assert.That(result.IsError, Is.False, "Async cache logic extraction must succeed");
        Assert.That(result.Error, Is.Null);

        // Compile check: the extracted method must be valid C# (await needs an async return type).
        var trusted = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var references = trusted.Split(System.IO.Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create("AsyncCacheCheck",
            syntaxTrees: [CSharpSyntaxTree.ParseText(result.UpdatedContent!)],
            options: new CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary),
            references: references);
        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.GetMessage())
            .ToList();
        Assert.That(errors, Is.Empty,
            "Extracted async cache method must compile: " + string.Join("; ", errors));
    }

    [Test]
    [Description("Pattern from MealSuggestionService: extract scoring calculation (decimal arithmetic)")]
    public async Task ExtractMethod_DecimalArithmetic_HasDecimalReturnType()
    {
        // Pattern from ScoringWeights usage in MealSuggestionService
        const string source = @"
public class MealScorer
{
    private const decimal UserRatingWeight = 8m;

    public decimal ScoreRecipe(decimal userRating)
    {
        return userRating * UserRatingWeight;
    }
}";
        SetSource(source, "MealScorer.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "MealScorer.cs", "ComputeRatingScore", "return userRating * UserRatingWeight");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("decimal ComputeRatingScore("),
            "Extracted method must have decimal return type (not void)");
        Assert.That(result.UpdatedContent, Does.Not.Contain("void ComputeRatingScore("),
            "Bug #12 guard: must NOT generate void for decimal-returning extraction");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // 10. ExtractMethodTool -> Additional realistic patterns from ExpressRecipe
    // ══════════════════════════════════════════════════════════════════════════

    [Test]
    [Description("Pattern from AllergenDetectionService: extract HashSet duplicate-check logic")]
    public async Task ExtractMethod_HashSetDuplicateCheck_ExtractedWithBoolReturnType()
    {
        const string source = @"
using System;
using System.Collections.Generic;
public class AllergenProcessor
{
    public bool ProcessAllergen(HashSet<Guid> seen, Guid allergenId)
    {
        return seen.Add(allergenId);
    }
}";
        SetSource(source, "AllergenProcessor.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "AllergenProcessor.cs", "TryAddAllergen", "return seen.Add(allergenId)");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("bool TryAddAllergen("),
            "Return type must be bool, not void (Bug #12 guard)");
    }

    [Test]
    [Description("Pattern from NutritionSummaryService: extract string.Format cache key construction")]
    public async Task ExtractMethod_StringFormatCacheKey_ExtractedWithStringReturnType()
    {
        // From: string planKey = string.Format("nutrition-plan:{0}:{1:yyyy-MM-dd}", userId, date)
        const string source = @"
using System;
public class NutritionService
{
    private const string KeyFmt = ""nutrition-plan:{0}"";
    public string BuildCacheKey(Guid userId)
    {
        return string.Format(KeyFmt, userId);
    }
}";
        SetSource(source, "NutritionService.cs");

        var result = await _engine.ExtractMethodSafeAsync(
            "NutritionService.cs", "FormatCacheKey", "return string.Format(KeyFmt, userId)");

        Assert.That(!result.IsError, Is.True, result.Error);
        Assert.That(result.UpdatedContent, Does.Contain("string FormatCacheKey("),
            "Return type must be string, not void (Bug #12 guard)");
    }
}
