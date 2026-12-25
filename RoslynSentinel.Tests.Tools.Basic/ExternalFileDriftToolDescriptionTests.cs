using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("AdminTools")] // sentinel:auto-category
public class ExternalFileDriftToolDescriptionTests
{
    [Test]
    public void ExternalFileDriftTool_Description_SaysDriftDoesNotHaltAndAcknowledgeOnlyEditsVisibilityList()
    {
        var method = typeof(AdminTools).GetMethod(nameof(AdminTools.ExternalFileDriftTool))!;
        var description = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.ComponentModel.DescriptionAttribute>(method)!.Description;

        Assert.That(description, Does.Contain("StaleRead"));
        Assert.That(description, Does.Contain("Acknowledge = remove files from the visibility list"));
        Assert.That(description, Does.Contain("does not change whether a write is allowed"));
        Assert.That(description, Does.Not.Contain("halts the session"));
        Assert.That(description, Does.Not.Contain("session is halted"));
    }
}
