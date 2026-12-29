using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public class WheelMotionTests
{
    [Theory]
    [InlineData(-60, 190)]
    [InlineData(60, 100)]
    public void SmallDeltasSurviveAnInvalidatedArrange(int next, int expected)
    {
        var wheel = new WheelMotion();
        var client = new object();
        Assert.Equal(145, wheel.Next(client, true, 100, 500, 60 * .75));
        Assert.Equal(expected, wheel.Next(client, false, 100, 500, -next * .75));
        Assert.Equal(expected - 45, wheel.Next(client, true, expected, 500, -45));
    }

    [Fact]
    public void NewDocumentAndOtherScrollClientsDoNotInheritTargets()
    {
        var wheel = new WheelMotion();
        var first = new object();
        var second = new object();
        Assert.Equal(70, wheel.Next(first, true, 0, 70, 90));
        Assert.Equal(60, wheel.Next(first, false, 0, 70, -10));
        Assert.Equal(10, wheel.Next(second, false, 0, 70, 10));
        wheel.Reset();
        Assert.Equal(5, wheel.Next(second, false, 0, 70, 5));
    }
}
