using Keypuncher.Core;

namespace Keypuncher.Core.Tests;

public class MouseExitGestureTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 18, 6, 0, TimeSpan.Zero);
    private static DateTimeOffset At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>Clicks the left button <paramref name="n"/> times from <paramref name="from"/>, 0.2 s apart; true if
    /// any release completed the exit.</summary>
    private static bool Click(MouseExitGesture g, int n, double from, double gap = 0.2)
    {
        var done = false;
        for (var i = 0; i < n; i++)
        {
            g.Left(true, At(from + i * gap));
            done |= g.Left(false, At(from + i * gap + 0.08));
        }
        return done;
    }

    [Fact]
    public void Five_left_clicks_under_a_held_right_button_exit()
    {
        var g = new MouseExitGesture();
        g.Right(true, At(0));
        Assert.False(Click(g, MouseExitGesture.Clicks - 1, 0.3));
        Assert.True(Click(g, 1, 2));
    }

    [Fact]
    public void Clicks_without_the_right_button_do_nothing()
    {
        var g = new MouseExitGesture();
        Assert.False(Click(g, 20, 0));
    }

    [Fact]
    public void Letting_go_of_the_right_button_starts_again()
    {
        var g = new MouseExitGesture();
        g.Right(true, At(0));
        Assert.False(Click(g, 4, 0.2));
        g.Right(false, At(1.2));
        g.Right(true, At(1.3));
        Assert.False(Click(g, 4, 1.4));
        Assert.True(Click(g, 1, 2.4));
    }

    [Fact]
    public void Too_slow_does_not_exit()
    {
        var g = new MouseExitGesture();
        g.Right(true, At(0));
        Assert.False(Click(g, 5, 0.5, gap: 1.5));
    }

    [Fact]
    public void A_palm_pressing_both_buttons_together_and_mashing_does_not_exit()
    {
        var g = new MouseExitGesture();
        // Left first, then right, both held; then the palm lifts and slaps again and again, both buttons each time.
        for (var i = 0; i < 20; i++)
        {
            var t = i * 0.3;
            Assert.False(g.Left(true, At(t)));
            g.Right(true, At(t + 0.01));
            Assert.False(g.Left(false, At(t + 0.1)));
            g.Right(false, At(t + 0.11));
        }
    }

    [Fact]
    public void The_left_button_held_before_the_right_does_not_count_its_release()
    {
        var g = new MouseExitGesture();
        g.Left(true, At(0));
        g.Right(true, At(0.1));
        Assert.False(g.Left(false, At(0.2)));
        Assert.Equal(0, g.Counted);
        Assert.False(Click(g, 4, 0.3));
        Assert.True(Click(g, 1, 1.5));
    }

    [Fact]
    public void After_exiting_it_needs_a_new_hold()
    {
        var g = new MouseExitGesture();
        g.Right(true, At(0));
        Assert.True(Click(g, 5, 0.2));
        Assert.False(Click(g, 10, 1.5));
    }
}
