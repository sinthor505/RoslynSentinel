// A SetUpFixture in a namespace covers that namespace and its children, so every test namespace
// in this project (RoslynSentinel.Tests.Resolution.*) is covered.
namespace RoslynSentinel.Tests.Resolution;

[SetUpFixture]
public sealed class LeakDetectorSetUp : RoslynSentinel.Tests.WorkingDirectoryLeakDetector
{
}
