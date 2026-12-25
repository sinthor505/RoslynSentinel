using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Server.Advanced.Response;
using RoslynSentinel.Tools.Core;
using System.Collections.Generic;
using NUnit.Framework;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Server;

public class ErrorPolicyClassifierKindTests
{
    [TestCase(FailureCode.NotFound, "document", ErrorPolicyTargetKind.File)]
    [TestCase(FailureCode.NotFound, "file", ErrorPolicyTargetKind.File)]
    [TestCase(FailureCode.NotFound, "class", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "interface", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "type", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "record", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "enum", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "enum member", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "method", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "member", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "declaration", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "property", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "field", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "constructor", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "parameter", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "attribute", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "namespace", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "symbol", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "container", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "using directive", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "git target", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "method body", null)]
    [TestCase(FailureCode.NotFound, "switch statement", null)]
    [TestCase(FailureCode.NotFound, "project", null)]
    [TestCase(FailureCode.NotFound, "statement", null)]
    [TestCase(FailureCode.NotFound, "statements", null)]
    [TestCase(FailureCode.NotFound, "expression", null)]
    [TestCase(FailureCode.NotFound, "snippet", null)]
    [TestCase(FailureCode.NotFound, "block", null)]
    [TestCase(FailureCode.NotFound, "someUnlistedKind", null)]
    [TestCase(FailureCode.NotFound, "Document", ErrorPolicyTargetKind.File)]
    [TestCase(FailureCode.NotFound, " FILE ", ErrorPolicyTargetKind.File)]
    [TestCase(FailureCode.NotFound, "ENUM MEMBER", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "  Class  ", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, null, null)]
    [TestCase(FailureCode.NotFound, "", null)]
    [TestCase(FailureCode.NotFound, "   ", null)]
    [TestCase(FailureCode.NotFound, "file", ErrorPolicyTargetKind.File)]
    [TestCase(FailureCode.NotFound, "method", ErrorPolicyTargetKind.Symbol)]
    [TestCase(FailureCode.NotFound, "operation", null)]
    [TestCase("FileNotFound", "file", null)]
    [TestCase("MethodNotFound", "method", null)]
    [TestCase("NoOperationBlobFound", "operation", null)]
    [TestCase("SyntaxRootNotFound", null, null)]
    [TestCase("NoReversibleItems", null, null)]
    [TestCase("GitPathNotFound", null, ErrorPolicyTargetKind.File)]
    [TestCase("GitPathNotFound", "file", ErrorPolicyTargetKind.File)]
    [TestCase("GitTargetNotFound", null, ErrorPolicyTargetKind.Symbol)]
    [TestCase("GitTargetNotFound", "git target", ErrorPolicyTargetKind.Symbol)]
    [TestCase("GitTargetNotFound", "document", ErrorPolicyTargetKind.Symbol)]
    [TestCase("Ambiguous", "document", null)]
    [TestCase("SolutionNotLoaded", "document", null)]
    [TestCase("PreconditionNotMet", null, null)]
    [TestCase(null, "document", null)]
    [TestCase("", "document", null)]
    public void MapKind_ReturnsExpectedTargetKind(string? errorCode, string? missingTargetKind, ErrorPolicyTargetKind? expected)
    {
        var actual = ErrorPolicyClassifier.MapKind(errorCode, missingTargetKind);

        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void Classifier_AgreesWithTheSets()
    {
        var offenders = new List<string>();
        foreach (var kind in MissingTargetKinds.FileKinds)
        {
            var actual = ErrorPolicyClassifier.MapKind(FailureCode.NotFound, kind);
            if (actual != ErrorPolicyTargetKind.File)
            {
                offenders.Add($"FileKinds '{kind}' mapped to {(actual?.ToString() ?? "null")}, expected File");
            }
        }

        foreach (var kind in MissingTargetKinds.SymbolKinds)
        {
            var actual = ErrorPolicyClassifier.MapKind(FailureCode.NotFound, kind);
            if (actual != ErrorPolicyTargetKind.Symbol)
            {
                offenders.Add($"SymbolKinds '{kind}' mapped to {(actual?.ToString() ?? "null")}, expected Symbol");
            }
        }

        foreach (var kind in MissingTargetKinds.UnmappedKinds)
        {
            var actual = ErrorPolicyClassifier.MapKind(FailureCode.NotFound, kind);
            if (actual is not null)
            {
                offenders.Add($"UnmappedKinds '{kind}' mapped to {actual}, expected null");
            }
        }

        Assert.That(offenders, Is.Empty,
            "ErrorPolicyClassifier.MapKind disagrees with MissingTargetKinds:\n" + string.Join("\n", offenders));
    }
}
