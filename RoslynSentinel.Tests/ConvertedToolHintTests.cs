using System;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

/// <summary>
/// Asserts that converted server-emitted hints are complete tool calls; add one test per converted message group.
/// </summary>
[TestFixture]
public class ConvertedToolHintTests
{

    [Test]
    public void OrientationCircuitBreaker_StateMessage_NamesCompleteCalls()
    {
        var breaker = new OrientationCircuitBreaker(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, tripThreshold: 2);
        breaker.RecordSearchOutcome(0);
        breaker.RecordSearchOutcome(0);

        var message = breaker.StateMessage();

        Assert.That(message, Is.Not.Null);
        Assert.That(message, Does.Contain("ListAll(reason:"));
        Assert.That(message, Does.Contain("ReadFile(reason:"));
    }
}
