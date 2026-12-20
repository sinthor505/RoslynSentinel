using RoslynSentinel.Engines.Core.EditValidation;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pure unit tests (no workspace) for MemberSnippetParser.CountCompleteMembers, the member-count predicate
// shared by DetectMultipleMemberDeclarations and the rejected-content classifier.
[TestFixture]
public class MemberSnippetParserCountTests
{
    [Test]
    [Category("RefactoringStructuralTools")]
    public void CountCompleteMembers_SingleMethod_ReturnsOne()
    {
        Assert.That(MemberSnippetParser.CountCompleteMembers("void A() { }"), Is.EqualTo(1));
    }

    [Test]
    [Category("RefactoringStructuralTools")]
    public void CountCompleteMembers_MethodAndField_ReturnsTwo()
    {
        Assert.That(MemberSnippetParser.CountCompleteMembers("void A() { }\r\nprivate int _b;"), Is.EqualTo(2));
    }

    // A statement fragment is not a member list: null (incomplete member) or 0 members; both map to Unspecified in RejectedContentClassifier.
    [Test]
    [Category("RefactoringStructuralTools")]
    public void CountCompleteMembers_StatementSource_IsNullOrZero()
    {
        Assert.That(MemberSnippetParser.CountCompleteMembers("return 5;"), Is.Null.Or.EqualTo(0));
    }
}
