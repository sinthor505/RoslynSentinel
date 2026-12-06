using RoslynSentinel.Git;
using RoslynSentinel.Services.Basic.GitOps;

namespace RoslynSentinel.Tests.Tools.Basic;

/// <summary>
/// Pins <see cref="GitHintText"/>: every defined key has a slot and a text, <c>Apply</c> leaves a result without hints
/// untouched and renders ErrorDetail-slot keys into ErrorDetail only. Only ErrorDetail-slot keys exist so far
/// (<see cref="GitHintText.SlotOf"/> maps all 23 table keys there), so the ErrorReplace, NotePrefix, NoteSuffix and Inline
/// joins cannot be reached through <c>Apply</c> yet; the Inline assertion below is written over every Inline-slot key and
/// becomes live when a later step adds one. TODO cover ErrorReplace/NotePrefix/NoteSuffix/Inline joins once Steps 6-7 add keys with those slots.
/// </summary>
[TestFixture]
[Category("GitHint")]
public class GitHintApplyTests
{
    private const string LockPath = "C:/repo/.git/index.lock";

    private static IEnumerable<GitTextHintKey> DefinedKeys() => Enum.GetValues<GitTextHintKey>().Where(k => k != GitTextHintKey.None);

    // The 22 keys that mirror GitErrorDetails (Step 1); keys added by Steps 6-7 are not table keys.
    private static IEnumerable<GitTextHintKey> TableKeys() => DefinedKeys().Where(k => k <= GitTextHintKey.HunkStale);

    private static GitHintFacts SomeFacts() => new() { LockPath = LockPath, Name = "n", Path = "p" };

    [Test]
    public void SlotOf_EveryDefinedKeyHasASlot_AndNoneHasNoSlot()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GitHintText.SlotOf(GitTextHintKey.None), Is.EqualTo(GitHintSlot.None));
            foreach (var key in DefinedKeys())
            {
                Assert.That(GitHintText.SlotOf(key), Is.Not.EqualTo(GitHintSlot.None), $"{key} must map to a slot");
            }
        }
    }

    [Test]
    public void SlotOf_TableKeys_AreErrorDetail()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var key in TableKeys())
            {
                Assert.That(GitHintText.SlotOf(key), Is.EqualTo(GitHintSlot.ErrorDetail), $"{key} is a table key");
            }
        }
    }

    [Test]
    public void SlotOf_UndefinedKey_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GitHintText.SlotOf((GitTextHintKey)9999));
    }

    [Test]
    public void Render_NoneAndUndefinedKey_Throw()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => GitHintText.Render(GitTextHintKey.None, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => GitHintText.Render((GitTextHintKey)9999, null));
        }
    }

    [Test]
    public void Render_EveryDefinedKey_ReturnsNonEmptyText()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var key in DefinedKeys())
            {
                Assert.That(GitHintText.Render(key, SomeFacts()), Is.Not.Empty, $"{key} must render text");
            }
        }
    }

    [Test]
    public void Render_TableKeys_EqualTheMatchingGitErrorDetailsText()
    {
        var expected = new Dictionary<GitTextHintKey, string>
        {
            [GitTextHintKey.PathNotFound] = GitErrorDetails.PathNotFound,
            [GitTextHintKey.IgnoredPath] = GitErrorDetails.IgnoredPath,
            [GitTextHintKey.NothingToCommit] = GitErrorDetails.NothingToCommit,
            [GitTextHintKey.OperationInProgress] = GitErrorDetails.OperationInProgress,
            [GitTextHintKey.RefRequiredReset] = GitErrorDetails.RefRequiredReset,
            [GitTextHintKey.RefRequiredRevert] = GitErrorDetails.RefRequiredRevert,
            [GitTextHintKey.RefRequiredCheckout] = GitErrorDetails.RefRequiredCheckout,
            [GitTextHintKey.RefRequiredStash] = GitErrorDetails.RefRequiredStash,
            [GitTextHintKey.RefRequiredTag] = GitErrorDetails.RefRequiredTag,
            [GitTextHintKey.RefRequiredWorktree] = GitErrorDetails.RefRequiredWorktree,
            [GitTextHintKey.AlreadyExists] = GitErrorDetails.AlreadyExists,
            [GitTextHintKey.TargetNotFound] = GitErrorDetails.TargetNotFound,
            [GitTextHintKey.InvalidName] = GitErrorDetails.InvalidName,
            [GitTextHintKey.WorkingTreeDirty] = GitErrorDetails.WorkingTreeDirty,
            [GitTextHintKey.NoChanges] = GitErrorDetails.NoChanges,
            [GitTextHintKey.StashConflict] = GitErrorDetails.StashConflict,
            [GitTextHintKey.Refused] = GitErrorDetails.Refused,
            [GitTextHintKey.HunkUnsupported] = GitErrorDetails.HunkUnsupported,
            [GitTextHintKey.HunkSelection] = GitErrorDetails.HunkSelection,
            [GitTextHintKey.IndexLocked] = GitErrorDetails.IndexLocked(LockPath),
            [GitTextHintKey.HookRejected] = GitErrorDetails.HookRejected,
            [GitTextHintKey.HunkStale] = GitErrorDetails.HunkStale
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(expected.Keys, Is.EquivalentTo(TableKeys()), "every table key is compared");
            foreach (var (key, text) in expected)
            {
                Assert.That(GitHintText.Render(key, SomeFacts()), Is.EqualTo(text), $"{key}");
            }
        }
    }

    [Test]
    public void Render_IndexLocked_WithoutFacts_UsesEmptyLockPath()
    {
        Assert.That(GitHintText.Render(GitTextHintKey.IndexLocked, null), Is.EqualTo(GitErrorDetails.IndexLocked(string.Empty)));
    }

    [Test]
    public void Apply_NullHints_ReturnsSameInstanceUnchanged()
    {
        var result = new GitTagResult { IsError = true, Error = "engine error", Note = "engine note" };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied, Is.SameAs(result));
            Assert.That(applied.Error, Is.EqualTo("engine error"));
            Assert.That(applied.ErrorDetail, Is.Null);
            Assert.That(applied.Note, Is.EqualTo("engine note"));
        }
    }

    [Test]
    public void Apply_EmptyHints_ReturnsSameInstanceUnchanged()
    {
        var result = new GitResult { IsError = true, Error = "engine error", Hints = new List<GitTextHint>() };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied, Is.SameAs(result));
            Assert.That(applied.Error, Is.EqualTo("engine error"));
            Assert.That(applied.ErrorDetail, Is.Null);
        }
    }

    [Test]
    public void Apply_ErrorDetailSlot_SetsErrorDetailOnly()
    {
        var result = new GitTagResult { IsError = true, Error = "engine error", Note = "engine note" };
        result.Hints = new[] { new GitTextHint(GitTextHintKey.NothingToCommit) };

        var applied = GitHintText.Apply(result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(applied, Is.SameAs(result));
            Assert.That(applied.ErrorDetail, Is.EqualTo(GitErrorDetails.NothingToCommit));
            Assert.That(applied.Error, Is.EqualTo("engine error"));
            Assert.That(applied.Note, Is.EqualTo("engine note"));
        }
    }

    [Test]
    public void Apply_IndexLocked_RendersLockPathFromFacts()
    {
        var result = new GitCommitResult { IsError = true, Error = "engine error" };
        result.Hints = new[] { new GitTextHint(GitTextHintKey.IndexLocked, new GitHintFacts { LockPath = LockPath }) };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.ErrorDetail, Is.EqualTo(GitErrorDetails.IndexLocked(LockPath)));
    }

    [Test]
    public void Apply_SeveralErrorDetailHints_LastInListOrderWins()
    {
        var result = new GitResult { IsError = true, Error = "engine error" };
        result.Hints = new[] { new GitTextHint(GitTextHintKey.NoChanges), new GitTextHint(GitTextHintKey.PathNotFound) };

        var applied = GitHintText.Apply(result);

        Assert.That(applied.ErrorDetail, Is.EqualTo(GitErrorDetails.PathNotFound));
    }

    [Test]
    public void Apply_InlineSlotKeys_LeaveNoTokenBehind_AndOtherSlotsLeaveTokensAlone()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var key in DefinedKeys())
            {
                var token = GitHintTokens.Inline(key);
                var result = new GitResult { IsError = true, Error = "before " + token + " after" };
                result.Hints = new[] { new GitTextHint(key, SomeFacts()) };

                var applied = GitHintText.Apply(result);

                if (GitHintText.SlotOf(key) == GitHintSlot.Inline)
                {
                    Assert.That(applied.Error, Is.EqualTo("before " + GitHintText.Render(key, SomeFacts()) + " after"), $"{key} token is replaced in place");
                    Assert.That(applied.Error, Does.Not.Contain(token), $"{key} leaves no token");
                }
                else
                {
                    Assert.That(applied.Error, Is.EqualTo("before " + token + " after"), $"{key} is not an Inline key, so its token is untouched");
                }
            }
        }
    }

    [Test]
    public void Apply_InlineSlotKeys_AreReplacedInStageHunksWarning_AndLeaveNoTokenBehind()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var key in DefinedKeys().Where(k => GitHintText.SlotOf(k) == GitHintSlot.Inline))
            {
                var token = GitHintTokens.Inline(key);
                var result = new GitStageHunksResult { Warning = "before " + token + " after" };
                result.Hints = new[] { new GitTextHint(key, SomeFacts()) };

                var applied = GitHintText.Apply(result);

                Assert.That(applied.Warning, Is.EqualTo("before " + GitHintText.Render(key, SomeFacts()) + " after"), $"{key} token is replaced in Warning");
                Assert.That(applied.Warning, Does.Not.Contain(token), $"{key} leaves no token in Warning");
            }
        }
    }

    [Test]
    public void RenderRootFailure_NoRepositoryFound_NamesLoadSolution()
    {
        var text = GitHintText.RenderRootFailure(GitRootFailure.NoRepositoryFound);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.StartWith("If the repository is elsewhere, call "));
            Assert.That(text, Does.Contain("LoadSolution"));
            Assert.That(text, Does.EndWith(" with a solution inside it first."));
        }
    }

    [Test]
    public void RenderRootFailure_EveryOtherFailure_IsEmpty()
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var failure in Enum.GetValues<GitRootFailure>().Where(f => f != GitRootFailure.NoRepositoryFound))
            {
                Assert.That(GitHintText.RenderRootFailure(failure), Is.Empty, $"{failure}");
            }
        }
    }
}
