using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class RestoreRequestTests
{
    private static ReadingPosition DragToEnd()
    {
        var position = new ReadingPosition();
        position.BeginVerticalDrag();
        position.TrackVerticalDrag(1000, 1000);
        position.EndVerticalDrag(false);
        return position;
    }

    [Fact]
    public void GrowthCoalescesWithoutReplacingTheQueuedCheckOrItsProgress()
    {
        var position = DragToEnd();
        var request = Assert.IsType<RestoreRequest>(position.EndTarget);
        Assert.True(request.TryQueue());
        var maximum = 1000d;
        for (var i = 0; i < 50; i++)
        {
            maximum += 10;
            position.Moved();
            Assert.Same(request, position.EndTarget);
            Assert.False(request.TryQueue());
        }

        Assert.True(request.TryEnter(position, alive: true));
        Assert.False(request.TryEnter(position, alive: true));
        Assert.Equal(EndStep.Move, request.CheckEnd(1000, maximum, laidOut: false, visible: false));
        Assert.Equal(EndStep.Wait, request.CheckEnd(1000, maximum, false, false));
        Assert.Equal(EndStep.Wait, request.CheckEnd(maximum, maximum, false, true));

        foreach (var growth in new double[] { 316, 1580, 129, 488 })
        {
            Assert.True(request.TryQueue());
            Assert.True(request.TryEnter(position, alive: true));
            Assert.Equal(EndStep.Move, request.CheckEnd(maximum, maximum + growth, false, false));
            maximum += growth;
        }
        Assert.Equal(5, request.Moves);
        Assert.Equal(EndStep.Wait, request.CheckEnd(maximum, maximum, true, false));
        Assert.Equal(EndStep.Visible, request.CheckEnd(maximum, maximum, true, true));
    }

    [Fact]
    public void TailLayoutAllowsOneFinalPlacementEvenIfMaximumDidNotChange()
    {
        var request = DragToEnd().EndTarget!;
        Assert.Equal(EndStep.Wait, request.CheckEnd(0, double.NaN, false, false));
        Assert.Equal(EndStep.Move, request.CheckEnd(900, 1200, false, false));
        Assert.Equal(EndStep.Move, request.CheckEnd(910, 1200, true, false));
        Assert.Equal(EndStep.Wait, request.CheckEnd(910, 1200, true, false));
        Assert.Equal(EndStep.Wait, request.CheckEnd(910, 1200, false, false));
        Assert.Equal(EndStep.Move, request.CheckEnd(910, 1100, true, false));
        Assert.Equal(EndStep.Visible, request.CheckEnd(1100, 1100, true, true));
        Assert.Equal(EndStep.Wait, request.CheckEnd(100, 100, false, false));
        Assert.Equal(EndStep.Move, request.CheckEnd(100, 1100, true, false));
    }

    [Fact]
    public void InterveningDuringWaitInvalidatesTheQueuedEndAndGrowthCannotReviveIt()
    {
        var position = DragToEnd();
        var request = position.EndTarget!;
        Assert.True(request.TryQueue());
        position.Intervene();
        position.Moved();
        Assert.Null(position.EndTarget);
        Assert.False(request.TryEnter(position, alive: true));
        Assert.False(position.FollowEnd);
    }

    [Fact]
    public void OldCheckCannotRunAfterCommitSwitchOrClose()
    {
        using var session = new ReadingSession();
        var position = DragToEnd();
        var old = position.EndTarget!;
        Assert.True(old.TryQueue());
        position.Commit(true, null);
        Assert.False(old.TryEnter(position, session.IsAlive));

        var current = position.EndTarget!;
        Assert.NotSame(old, current);
        Assert.True(current.TryQueue());
        position.Commit(false, null);
        Assert.Null(position.EndTarget);
        Assert.False(current.TryEnter(position, session.IsAlive));

        var other = DragToEnd();
        var pending = other.EndTarget!;
        Assert.True(pending.TryQueue());
        session.Dispose();
        Assert.False(pending.TryEnter(other, session.IsAlive));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReloadDuringReflowKeepsTheTargetUntilTheReaderTakesOver(bool reverse)
    {
        var position = new ReadingPosition();
        const string text = "原来的一段\n\n中途的一段\n\n回看的一段";
        var doc = MarkdownReader.Parse(text);
        var original = LocationMatcher.Capture(doc, 0, 0, 2, 134, 28.9);
        var temporary = LocationMatcher.Capture(doc, 0, 1, 3, 140, 28.9);
        var current = LocationMatcher.Capture(doc, 0, 2, 4, 151, 28.9);
        var request = new RestoreRequest(position, Destination.Character, position.BeforeResize(original));
        Assert.True(request.TryQueue());
        Assert.False(request.TryQueue());
        if (reverse)
        {
            position.Intervene();
            Assert.False(request.TryEnter(position, alive: true));
        }

        var chosen = position.Commit(true, reverse ? current : temporary, request);
        var expected = reverse ? current : original;
        Assert.Same(expected, chosen);
        var updated = MarkdownReader.Parse(string.Concat(Enumerable.Repeat("前插\n\n", 16)) + text);
        var match = LocationMatcher.Match(updated, chosen!, position.Version);
        Assert.Equal(LocationMatchKind.UniqueContext, match.Kind);
        Assert.Equal(expected.BlockIndex + 16, match.BlockIndex);
        Assert.Equal(expected.CharOffset, match.CharOffset);
        Assert.False(request.TryEnter(position, alive: true));
        Assert.Null(position.Commit(true, null, request));
    }

    [Fact]
    public void ATemporaryLimitCannotConsumeTheCorrectionBeforeTheCharacterCanReachItsY()
    {
        var request = new RestoreRequest(new ReadingPosition(), Destination.Character);
        Assert.Equal(CharacterStep.Wait, request.CheckCharacter(600, 0, 1000, 500, 1200, false, out _));
        Assert.Equal(0, request.Moves);
        Assert.Equal(CharacterStep.Place, request.CheckCharacter(600, 0, 1800, 500, 1200, false, out var first));
        Assert.Equal(1200, first);
        Assert.Equal(CharacterStep.Adjust, request.CheckCharacter(600, first, 1900, 500, 15, false, out var fine));
        Assert.Equal(1215, fine);
        Assert.Equal(CharacterStep.Stop, request.CheckCharacter(600, fine, 2000, 500, 15, true, out _));
        Assert.Equal(2, request.Moves);
        Assert.Equal(CharacterStep.Place, request.CheckCharacter(460, fine, 2500, 500, 800, true, out _));
        Assert.Equal(CharacterStep.Stop, request.CheckCharacter(460, 2015, 2700, 500, -501, true, out _));
    }
}
