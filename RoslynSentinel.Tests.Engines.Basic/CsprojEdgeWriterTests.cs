using System.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// CsprojEdgeWriter.Splice on in-memory csproj bytes.
/// Fixture justification: Splice is bytes in, text out, so no workspace or disk is needed; the rows pin BOM and EOL
/// preservation and idempotence on the exact bytes a caller would write back.
/// </summary>
[TestFixture]
public sealed class CsprojEdgeWriterTests
{
    private const string Csproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n" +
        "  <PropertyGroup>\r\n" +
        "    <TargetFramework>net10.0</TargetFramework>\r\n" +
        "  </PropertyGroup>\r\n" +
        "</Project>\r\n";

    private const string ProjectReferenceItem = "<ProjectReference Include=\"..\\Core\\Core.csproj\" />";
    private const string InternalsVisibleToItem = "<InternalsVisibleTo Include=\"App\" />";

    private static readonly NeededProjectEdge[] Edges =
    [
        new(ProjectEdgeKind.ProjectReference, "App", "Core", "reason"),
        new(ProjectEdgeKind.InternalsVisibleTo, "Core", "App", "reason"),
    ];

    [Test]
    public void Splice_PreservesCrlfAndBom_Idempotent()
    {
        // Pins: a CRLF+BOM csproj keeps its BOM and CRLF, only the added ItemGroup differs, and splicing the result again is a no-op.
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes(Csproj)).ToArray();
        var prefix = "﻿" + Csproj.Substring(0, Csproj.LastIndexOf("</Project>", StringComparison.Ordinal));
        const string tail = "</Project>\r\n";

        var spliced = CsprojEdgeWriter.Splice(bytes, Edges);

        var keepsBom = spliced.StartsWith('﻿');
        Assert.That(keepsBom, Is.True);
        var startsWithPrefix = spliced.StartsWith(prefix, StringComparison.Ordinal);
        Assert.That(startsWithPrefix, Is.True);
        Assert.That(spliced, Does.EndWith(tail));
        var added = spliced.Substring(prefix.Length, spliced.Length - prefix.Length - tail.Length);
        Assert.That(added, Does.Contain("<ItemGroup>"));
        Assert.That(added, Does.Contain(ProjectReferenceItem));
        Assert.That(added, Does.Contain(InternalsVisibleToItem));
        Assert.That(spliced.Replace("\r\n", string.Empty), Does.Not.Contain('\n'));

        var again = CsprojEdgeWriter.Splice(Encoding.UTF8.GetBytes(spliced), Edges);
        Assert.That(again, Is.EqualTo(spliced));
    }

    [Test]
    public void Splice_LfFileWithoutBom_KeepsLfAndIsIdempotent()
    {
        // Pins: an LF file without a BOM gets LF-only added lines, gains no BOM, and splicing the result again is a no-op.
        var lf = Csproj.Replace("\r\n", "\n");

        var spliced = CsprojEdgeWriter.Splice(Encoding.UTF8.GetBytes(lf), Edges);

        var gainedBom = spliced.StartsWith('﻿');
        Assert.That(gainedBom, Is.False);
        Assert.That(spliced, Does.Not.Contain('\r'));
        Assert.That(spliced, Does.Contain(ProjectReferenceItem));
        Assert.That(CsprojEdgeWriter.Splice(Encoding.UTF8.GetBytes(spliced), Edges), Is.EqualTo(spliced));
    }

    [Test]
    public void Splice_WithInternalsVisibleToName_WritesTheMappedIncludeValue()
    {
        // Pins: the optional mapper turns the receiving project name into the friend assembly name written as the InternalsVisibleTo Include.
        var spliced = CsprojEdgeWriter.Splice(
            Encoding.UTF8.GetBytes(Csproj),
            Edges,
            internalsVisibleToName: project => project == "App" ? "App.Assembly" : project);

        Assert.That(spliced, Does.Contain("<InternalsVisibleTo Include=\"App.Assembly\" />"));
        Assert.That(spliced, Does.Not.Contain(InternalsVisibleToItem));
        Assert.That(spliced, Does.Contain(ProjectReferenceItem));
    }

    [Test]
    public void Splice_WithoutInternalsVisibleToName_WritesTheProjectNameAsBefore()
    {
        // Pins: with no mapper the InternalsVisibleTo Include is the project name, the output of an explicit identity mapper, and the existing call shape is unchanged.
        var bytes = Encoding.UTF8.GetBytes(Csproj);

        var withoutMapper = CsprojEdgeWriter.Splice(bytes, Edges);

        Assert.That(withoutMapper, Does.Contain(InternalsVisibleToItem));
        Assert.That(CsprojEdgeWriter.Splice(bytes, Edges, internalsVisibleToName: project => project), Is.EqualTo(withoutMapper));
    }

    [Test]
    public void Splice_NoClosingProjectTag_ThrowsTargetIneligible()
    {
        // Pins: a csproj without a closing </Project> tag is refused as TargetIneligible instead of being spliced into.
        var truncated = Csproj.Replace("</Project>\r\n", string.Empty);

        var error = Assert.Throws<TargetIneligibleException>(() => CsprojEdgeWriter.Splice(Encoding.UTF8.GetBytes(truncated), Edges));

        Assert.That(error!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }
}
