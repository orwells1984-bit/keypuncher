using Keypuncher.Core;

namespace Keypuncher.Core.Tests;

public class GameBarPlanTests
{
    private static readonly DateTime ToyStarted = new(2026, 12, 6, 7, 16, 23);

    /// <summary>2026-12-06: GameBar.exe and the Xbox app started 2.5 minutes into play. A Game Bar already waiting in
    /// the background shows its overlay without a new process, so it goes whenever it started.</summary>
    [Theory]
    [InlineData("GameBar", 7, 18, true)]
    [InlineData("GameBarFTServer", 7, 18, true)]
    [InlineData("gamebar", 6, 0, true)]
    [InlineData("XboxPcAppFT", 7, 18, true)]
    [InlineData("XboxPcApp", 7, 18, true)]
    [InlineData("XboxPcApp", 6, 0, false)]   // a grown-up's own, open before the toy
    [InlineData("SnippingTool", 7, 18, false)]
    [InlineData("explorer", 7, 18, false)]
    public void Game_Bar_always_goes_and_the_Xbox_app_only_if_it_came_after_the_toy(string name, int hour, int minute, bool close) =>
        Assert.Equal(close, GameBarPlan.ShouldClose(name, new DateTime(2026, 12, 6, hour, minute, 57), ToyStarted));

    [Fact]
    public void An_Xbox_app_whose_start_is_unknown_is_left_alone()
    {
        Assert.False(GameBarPlan.ShouldClose("XboxPcApp", null, ToyStarted));
        Assert.True(GameBarPlan.ShouldClose("GameBar", null, ToyStarted));
    }

    [Fact]
    public void A_killed_runs_note_is_what_the_setting_was()
    {
        Assert.Equal(1, GameBarPlan.Original(now: 0, noted: 1));          // the killed run left it off
        Assert.Equal(GameBarPlan.Absent, GameBarPlan.Original(now: 0, noted: GameBarPlan.Absent));
        Assert.Equal(1, GameBarPlan.Original(now: 1, noted: null));
        Assert.Equal(0, GameBarPlan.Original(now: 0, noted: null));       // a grown-up turned it off: stays off
        Assert.Equal(GameBarPlan.Absent, GameBarPlan.Original(now: null, noted: null));
    }
}
