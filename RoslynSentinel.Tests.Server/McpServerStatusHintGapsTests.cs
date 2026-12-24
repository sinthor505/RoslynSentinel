using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Rendering;
using RoslynSentinel.Server.Advanced.ServerControl;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class McpServerStatusHintGapsTests
{
    private FakeWorkspaceManager _manager = null!;

    [SetUp]
    public void SetUp() =>
        _manager = FakeWorkspaceManager.ReadWrite();

    [TearDown]
    public void TearDown() => _manager.Dispose();

    private McpServerStatusResult Call(IHintGapRecorder? recorder)
    {
        var none = new HashSet<string>();
        var tools = new ServerStatusTools(
            _manager,
            new ActiveToolSurface("test", none, none, new HashSet<string>(), new HashSet<string>(), null),
            new StoppedByScriptMarker(WasFound: false, Details: null),
            reloadFailureProvider: _manager.LoadTracking,
            hintGapRecorder: recorder);

        var result = (SentinelCallToolResult<McpServerStatusResult>)tools.McpServerStatusTool("test reason");
        return result.SuccessData!;
    }

    [Test]
    public void ListsRecordedGaps_DefaultCall()
    {
        var recorder = new FakeHintGapRecorder(
        [
            new HintGap("TargetNotFoundHint", "Symbol", HintGapKind.SurfaceGap, ["Search"], null, 3),
            new HintGap("GitHint", "GitTarget", HintGapKind.MissingHint, [], "reason", 0),
        ]);

        var status = Call(recorder);

        var gaps = status.ToolSurface.HintGaps;
        Assert.That(gaps, Is.Not.Null);
        Assert.That(gaps!, Has.Count.EqualTo(2));

        Assert.That(gaps[0].FactType, Is.EqualTo("TargetNotFoundHint"));
        Assert.That(gaps[0].Key, Is.EqualTo("Symbol"));
        Assert.That(gaps[0].Kind, Is.EqualTo(HintGapKind.SurfaceGap));
        Assert.That(gaps[0].Tools, Is.EqualTo(new[] { "Search" }));
        Assert.That(gaps[0].Count, Is.EqualTo(3));

        Assert.That(gaps[1].FactType, Is.EqualTo("GitHint"));
        Assert.That(gaps[1].Key, Is.EqualTo("GitTarget"));
        Assert.That(gaps[1].Kind, Is.EqualTo(HintGapKind.MissingHint));
        Assert.That(gaps[1].Tools, Is.Empty);
        Assert.That(gaps[1].Count, Is.EqualTo(0));
    }

    [Test]
    public void OmitsHintGapsWhenEmpty()
    {
        var status = Call(new FakeHintGapRecorder([]));
        Assert.That(status.ToolSurface.HintGaps, Is.Null);

        var noRecorder = Call(null);
        Assert.That(noRecorder.ToolSurface.HintGaps, Is.Null);
    }

    private sealed class FakeHintGapRecorder : IHintGapRecorder
    {
        private readonly IReadOnlyList<HintGap> _gaps;

        public FakeHintGapRecorder(IReadOnlyList<HintGap> gaps) => _gaps = gaps;

        public void Record(string factType, string key, HintGapKind kind, IReadOnlyList<string> tools, string? reason)
        {
        }

        public void SetPredicted(IReadOnlyList<HintGap> predicted)
        {
        }

        public IReadOnlyList<HintGap> Snapshot() => _gaps;
    }
}
