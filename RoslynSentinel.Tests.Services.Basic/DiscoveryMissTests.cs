using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the DiscoveryEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 1).
// Each producer is driven through the tool that hosts it: a near-miss name gets the ranked "Did you mean" candidate with its retry, an unrelated
// name gets the no-similar-name fact, and a refused call writes nothing (none of these tools writes, so the file text is compared before and after).
// Producers covered: FindAttributeUsagesAsync (project lookup, through QuerySymbolRelationships attributeUsages), FindBestInsertionPointAsync (file
// lookup and type lookup, through GetBestInsertionPoint), PreviewRenameImpactAsync (file lookup, through PreviewRenameImpact).
// GetPublicApiSurfaceAsync (project lookup) is covered in Tests.Tools.Advanced (ProjectStructureMissAdvancedTests) because its tool is Advanced.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class DiscoveryMissTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        [Obsolete]
        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    private static SymbolRelationshipService RelationshipTools(InMemoryWorkspace workspace)
    {
        return Support.Basic.TestTools.Create<SymbolRelationshipService>(workspace.Manager);
    }

    // Runs one refused call: a NotFound error and the file untouched. Returns the error, for its facts and message.
    private static async Task<ResultError> RunMissErrorAsync(Func<InMemoryWorkspace, Task<ResultError?>> call)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var error = await call(workspace);
        Assert.That(error, Is.Not.Null, "the call must be refused");
        Assert.That(error!.ErrorCode, Is.EqualTo(nameof(FailureCode.NotFound)));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        return error;
    }

    private static async Task<string> RunMissAsync(Func<InMemoryWorkspace, Task<(bool IsError, string? Code, string? Message)>> call)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var (isError, code, message) = await call(workspace);
        Assert.That(isError, Is.True, message);
        Assert.That(code, Is.EqualTo(nameof(FailureCode.NotFound)), message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        return message ?? string.Empty;
    }

    // ---- QuerySymbolRelationships(attributeUsages, projectName): FindAttributeUsagesAsync ----

    [Test]
    [Category("DiscoveryEngine")]
    public async Task QuerySymbolRelationshipsAttributeUsages_MisspeltProject_OffersTheNearProjectAsync()
    {
        var message = await RunMissAsync(async w =>
        {
            var r = await TestCall.Run(() => RelationshipTools(w).QuerySymbolRelationships(reason: "test message", name: "Obsolete", searchKind: FindUsagesSearchKind.attributeUsages, projectName: "InMemoryProjct"));
            return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message);
        });
        Assert.That(message, Does.Contain("Did you mean 'InMemoryProject'? Retry with projectName: 'InMemoryProject'."));
        Assert.That(message, Does.Contain("Loaded projects: InMemoryProject."));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("DiscoveryEngine")]
    public async Task QuerySymbolRelationshipsAttributeUsages_NoSimilarProject_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(async w =>
        {
            var r = await TestCall.Run(() => RelationshipTools(w).QuerySymbolRelationships(reason: "test message", name: "Obsolete", searchKind: FindUsagesSearchKind.attributeUsages, projectName: "Zzz.Missing"));
            return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message);
        });
        Assert.That(message, Does.Contain("No loaded project has a similar name to 'Zzz.Missing'."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- GetBestInsertionPoint: FindBestInsertionPointAsync (file lookup, then type lookup) ----

    [Test]
    [Category("DiscoveryEngine")]
    public async Task GetBestInsertionPoint_MisspeltFile_OffersTheNearFileAsync()
    {
        var error = await RunMissErrorAsync(async w =>
        {
            var r = await ServiceError.ExpectAsync(() => RelationshipTools(w).GetBestInsertionPoint(reason: "test message", filePath: w.PathOf("Calcs.cs"), containerName: "OrderPricingCalculator", memberKind: InsertionMemberKind.method));
            return r;
        });
        Assert.That(error.Message, Does.Contain("was not found in the loaded solution"));
        Assert.That(error.Message, Does.Contain("Did you mean one of these?"));
        Assert.That(error.Message, Does.Contain("Calc.cs"));
        Assert.That(error.Facts.OfType<FileNotFoundHint>().Where(hint => hint.Key == FileNotFoundHintKey.Candidate).Select(hint => Path.GetFileName(hint.Path)), Is.EqualTo(new[] { FileName }), "the near file travels as a Candidate fact");
        AssertFactsAndOptionsOnly(error.Message);
    }

    [Test]
    [Category("DiscoveryEngine")]
    public async Task GetBestInsertionPoint_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(async w =>
        {
            var r = await TestCall.Run(() => RelationshipTools(w).GetBestInsertionPoint(reason: "test message", filePath: w.PathOf("Zzzqqq.cs"), containerName: "OrderPricingCalculator", memberKind: InsertionMemberKind.method));
            return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message);
        });
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("DiscoveryEngine")]
    public async Task GetBestInsertionPoint_MisspeltType_OffersTheNearTypeAsync()
    {
        var error = await RunMissErrorAsync(async w =>
        {
            var r = await ServiceError.ExpectAsync(() => RelationshipTools(w).GetBestInsertionPoint(reason: "test message", filePath: w.PathOf(FileName), containerName: "OrderPricingCalculatr", memberKind: InsertionMemberKind.method));
            return r;
        });
        var retry = error.Facts.OfType<RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)).ToList();
        Assert.That(retry, Is.EqualTo(new[] { ("OrderPricingCalculator", "OrderPricingCalculatr", "OrderPricingCalculator") }));
        AssertFactsAndOptionsOnly(error.Message);
    }

    [Test]
    [Category("DiscoveryEngine")]
    public async Task GetBestInsertionPoint_NoSimilarType_StatesTheNoCandidateFactAsync()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var r = await TestCall.Run(() => RelationshipTools(workspace).GetBestInsertionPoint(reason: "test message", filePath: workspace.PathOf(FileName), containerName: AlienName, memberKind: InsertionMemberKind.method));
        Assert.That(r.IsError, Is.True);
        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = r.ErrorData?.Message ?? string.Empty;
        DeclarationNotFoundAssert.HasHint(r.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(FileName));
        Assert.That(r.ErrorData!.Facts.OfType<RetryTargetHint>(), Is.Empty, "no similar name, so no retry fact");
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
    }

    // ---- PreviewRenameImpact: PreviewRenameImpactAsync (file lookup) ----

    [Test]
    [Category("DiscoveryEngine")]
    public async Task PreviewRenameImpact_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(async w =>
        {
            var r = await TestCall.Run(() => RelationshipTools(w).PreviewRenameImpact(reason: "test message", filePath: w.PathOf("Calcs.cs"), symbolName: "ComputeTotal"));
            return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message);
        });
        Assert.That(message, Does.Contain("was not found in the loaded solution"));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Calc.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("DiscoveryEngine")]
    public async Task PreviewRenameImpact_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(async w =>
        {
            var r = await TestCall.Run(() => RelationshipTools(w).PreviewRenameImpact(reason: "test message", filePath: w.PathOf("Zzzqqq.cs"), symbolName: "ComputeTotal"));
            return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message);
        });
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }
}
