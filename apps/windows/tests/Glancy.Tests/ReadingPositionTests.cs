using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class ReadingPositionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChapterSurvivesIdleCaptureAndReflowUntilInputOrExternalScrolling(bool external)
    {
        var document = MarkdownReader.Parse("## 节 10821\n\n正文示例。");
        var chapter = LocationMatcher.Capture(document, 0, 0, 0, 24, 30.43);
        var body = LocationMatcher.Capture(document, 0, 1, 1, 175, 30.43);
        var position = new ReadingPosition();
        position.FollowHeading(chapter);
        position.Moved();
        position.Store(body, position.UserSequence);
        Assert.Same(body, position.Cached);
        Assert.Same(chapter, position.BeforeResize(body));
        Assert.Same(chapter, position.HeadingTarget);
        if (external) position.Moved(external: true);
        else position.Intervene();
        Assert.Null(position.HeadingTarget);
        Assert.Same(body, position.BeforeResize(body));
    }

    [Fact]
    public void ChapterDoesNotFollowAnOldVersionOrAPassiveParagraph()
    {
        var document = MarkdownReader.Parse("## 节 10821\n\n正文示例。");
        var position = new ReadingPosition();
        position.FollowHeading(LocationMatcher.Capture(document, 0, 1, 0, 24, 30.43));
        Assert.Null(position.HeadingTarget);
        var heading = LocationMatcher.Capture(document, 0, 0, 0, 24, 30.43);
        position.FollowHeading(heading);
        position.Commit(true, heading);
        Assert.Null(position.HeadingTarget);
        position.FollowHeading(heading);
        Assert.Null(position.HeadingTarget);
        Assert.Null(position.BeforeResize(null));
    }

    [Fact]
    public void ADelayedPictureCanUseTheVisibleLineImmediatelyBelowThePlaceholder()
    {
        // In a 710-high window the first readable line was around y=282
        // including the 52 DIP title bar, beyond the usual ±56 DIP band.
        const double height = 710 - 52;
        var probe = ReadingPosition.BelowPicture(height, 90, 210, 30.43);
        Assert.InRange(Assert.IsType<double>(probe), 277 - 52, 302 - 52);
        Assert.True(ReadingPosition.ReadingLine(height) + 56 < 277 - 52);
        Assert.Null(ReadingPosition.BelowPicture(height, 250, 410, 30.43));
        Assert.Null(ReadingPosition.BelowPicture(height, -215, -2, 30.43));
        Assert.Null(ReadingPosition.BelowPicture(height, 35, 647, 30.43));
    }

    [Fact]
    public void RepeatedSaveKeepsUnplacedProgressUntilUserTakesOverOrFileChanges()
    {
        var position = new ReadingPosition();
        RestoreRequest Pending() => new(position, Destination.Progress) { Fraction = .75 };
        var pending = Pending();
        var top = At(position.Version, 0);
        position.Store(top, position.UserSequence);
        Assert.Null(position.Commit(true, top, pending, out var fraction));
        Assert.Equal(.75, fraction);
        var moved = At(position.Version, 1);
        Assert.Equal(moved, position.Commit(true, moved, pending, out fraction));
        Assert.Null(fraction);
        pending = Pending();
        position.Intervene();
        moved = At(position.Version, 1);
        Assert.Equal(moved, position.Commit(true, moved, pending, out fraction));
        Assert.Null(fraction);
        Assert.Null(position.Commit(false, null, Pending(), out fraction));
        Assert.Null(fraction);
    }

    private static ReadingAnchor At(int version, int index) =>
        LocationMatcher.Capture(MarkdownReader.Parse("甲段中间\n\n乙段中间"), version, index, 2, 79, 28.9);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UserMovesBeforeDebounceAndPendingReadCanStillCommit(bool canMeasure)
    {
        using var session = new ReadingSession();
        var position = new ReadingPosition();
        position.Commit(false, null);
        var old = At(position.Version, 0);
        var sequence = position.UserSequence;
        position.Store(old, sequence);
        Assert.Equal(old, position.BeforeResize(null));
        var load = session.BeginLoad();
        position.Intervene();
        position.Store(old, sequence);
        Assert.Null(position.Cached);
        Assert.Null(position.ResizeOrigin);
        Assert.True(session.IsCurrent(load));

        var latest = canMeasure ? At(position.Version, 1) : null;
        Assert.Equal(latest, position.Commit(true, latest));
        Assert.Equal(2, position.Version);
        position.Store(old, position.UserSequence);
        Assert.Null(position.Cached);
    }

    [Fact]
    public void ResizeKeepsInitialCharacterButReloadPrefersCurrentLayoutAndSwitchDiscardsBoth()
    {
        var position = new ReadingPosition();
        var initial = At(0, 0);
        var other = At(0, 1);
        Assert.Same(initial, position.BeforeResize(initial));
        position.Store(other, position.UserSequence);
        Assert.Same(initial, position.BeforeResize(other));
        position.Moved();
        Assert.Null(position.Cached);
        position.Store(initial, position.UserSequence);
        Assert.Same(other, position.Commit(true, other));
        Assert.Null(position.ResizeOrigin);
        position.Store(At(1, 0), position.UserSequence);
        Assert.Null(position.Commit(false, At(1, 1)));
        Assert.Null(position.Cached);
    }

    [Fact]
    public void OnlyACompletedVerticalDragAtTheLimitFollowsRangeGrowth()
    {
        var position = new ReadingPosition();
        position.TrackVerticalDrag(100, 100);
        position.EndVerticalDrag(false);
        Assert.False(position.FollowEnd);
        position.BeginVerticalDrag();
        position.TrackVerticalDrag(100, 100);
        position.TrackVerticalDrag(99.9, 100);
        position.EndVerticalDrag(false);
        Assert.False(position.FollowEnd);
        position.BeginVerticalDrag();
        position.TrackVerticalDrag(100, 100);
        position.EndVerticalDrag(true);
        Assert.False(position.FollowEnd);

        for (var i = 0; i < 2; i++)
        {
            position.BeginVerticalDrag();
            position.TrackVerticalDrag(100 + i, 100 + i);
            Assert.False(position.FollowEnd);
            position.EndVerticalDrag(false);
            position.Moved();
            Assert.True(position.FollowEnd);
            position.Intervene();
            Assert.False(position.FollowEnd);
        }
    }

    [Fact]
    public void ExternalScrollInvalidatesResizeOriginAndEndIntent()
    {
        var position = new ReadingPosition();
        position.BeforeResize(At(0, 0));
        position.Moved(external: true);
        Assert.Null(position.ResizeOrigin);
        position.BeginVerticalDrag();
        position.TrackVerticalDrag(200, 200);
        position.EndVerticalDrag(false);
        Assert.True(position.FollowEnd);
        position.Moved(external: true);
        Assert.False(position.FollowEnd);
    }

    [Fact]
    public void OnlyOneMeasuredFineCorrectionWithinViewportAndScrollRange()
    {
        Assert.Equal(6100, ReadingPosition.NextOffset(0, 100, 8000, 600, 6000));
        Assert.Equal(6058, ReadingPosition.NextOffset(1, 6100, 8000, 600, -42));
        Assert.Null(ReadingPosition.NextOffset(2, 6058, 8000, 600, -42));
        Assert.Null(ReadingPosition.NextOffset(1, 6100, 8000, 600, -601));
        Assert.Equal(8000, ReadingPosition.NextOffset(1, 7990, 8000, 600, 40));
        Assert.Null(ReadingPosition.NextOffset(1, 8000, 8000, 600, 40));
        Assert.Null(ReadingPosition.NextOffset(0, 0, 8000, 600, double.NaN));
    }
}
