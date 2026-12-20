using Keypuncher.Core;

namespace Keypuncher.Core.Tests;

public class ReflexInputTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    private static KeyPress Down(int scan, double ms) => new(T0.AddMilliseconds(ms), scan, "a", false, true);
    private static KeyPress Up(int scan, double ms) => new(T0.AddMilliseconds(ms), scan, "a", false, false);

    [Fact]
    public void A_single_press_answers_immediately()
    {
        var g = new MashGrouper();
        var (kind, ev) = g.Feed(Down(0x1E, 0));
        Assert.Equal(PressKind.Single, kind);
        Assert.Equal(1, ev!.Intensity);
    }

    [Fact]
    public void Three_keys_within_the_window_make_one_mash()
    {
        var g = new MashGrouper();
        Assert.Equal(PressKind.Single, g.Feed(Down(0x1E, 0)).Kind);
        Assert.Equal(PressKind.Absorbed, g.Feed(Down(0x1F, 10)).Kind);
        var (kind, ev) = g.Feed(Down(0x20, 20));
        Assert.Equal(PressKind.Mash, kind);
        Assert.Equal(3, ev!.Intensity);
        Assert.Equal(PressKind.Absorbed, g.Feed(Down(0x21, 30)).Kind);
    }

    [Fact]
    public void Keys_further_apart_are_separate_presses()
    {
        var g = new MashGrouper();
        Assert.Equal(PressKind.Single, g.Feed(Down(0x1E, 0)).Kind);
        Assert.Equal(PressKind.Single, g.Feed(Down(0x1F, 100)).Kind);
    }

    [Fact]
    public void A_held_key_repeats_three_times_then_goes_quiet()
    {
        var g = new MashGrouper();
        g.Feed(Down(0x1E, 0));
        var kinds = Enumerable.Range(1, 6).Select(i => g.Feed(Down(0x1E, 500 + (i * 33))).Kind).ToList();
        Assert.Equal([PressKind.Repeat, PressKind.Repeat, PressKind.Repeat, PressKind.Ignored, PressKind.Ignored, PressKind.Ignored], kinds);

        g.Feed(Up(0x1E, 1000));
        Assert.Equal(PressKind.Single, g.Feed(Down(0x1E, 1200)).Kind);
    }

    [Fact]
    public void Keys_held_down_never_block_new_ones()
    {
        // A palm leaning on five keys, the last one auto-repeating, while other fingers keep pressing.
        var g = new MashGrouper();
        foreach (var (scan, i) in new[] { 0x1E, 0x1F, 0x20, 0x21, 0x22 }.Select((s, i) => (s, i)))
            g.Feed(Down(scan, i * 10));
        for (var t = 500; t < 3000; t += 33) g.Feed(Down(0x22, t));

        Assert.Equal(PressKind.Single, g.Feed(Down(0x10, 3000)).Kind);
        Assert.Equal(PressKind.Single, g.Feed(Down(0x11, 3300)).Kind);
        Assert.Equal(PressKind.Single, g.Feed(Down(0x12, 3600)).Kind);
    }

    [Fact]
    public void A_key_whose_release_went_missing_is_a_fresh_press_next_time()
    {
        var g = new MashGrouper();
        g.Feed(Down(0x1E, 0));
        for (var t = 500; t < 1000; t += 33) g.Feed(Down(0x1E, t));
        // The key-up went to another window, so the toy still thinks the key is held and gone quiet.
        Assert.Equal(PressKind.Single, g.Feed(Down(0x1E, 5000)).Kind);
    }

    [Fact]
    public void Keyboard_left_is_screen_left_and_top_row_is_higher()
    {
        var q = KeyboardGeometry.Position(0x10);
        var p = KeyboardGeometry.Position(0x19);
        var z = KeyboardGeometry.Position(0x2C);
        Assert.True(q.X < p.X);
        Assert.True(q.Y < z.Y);
        Assert.InRange(KeyboardGeometry.Position(0xE04B).X, 0, 1); // unknown keys still land on screen
    }

    [Fact]
    public void Every_key_of_a_full_size_iso_keyboard_has_its_place()
    {
        int[] keys =
        [
            0x01, .. Enumerable.Range(0x3B, 10), 0x57, 0x58, 0xE037, 0x46, 0x45,           // Esc, F1-F12, PrtSc, ScrLk, Pause
            0x29, .. Enumerable.Range(0x02, 12), 0x0E, 0xE052, 0xE047, 0xE049, 0xE045, 0xE035, 0x37, 0x4A,
            0x0F, .. Enumerable.Range(0x10, 12), 0x1C, 0xE053, 0xE04F, 0xE051, 0x47, 0x48, 0x49, 0x4E,
            0x3A, .. Enumerable.Range(0x1E, 11), 0x2B, 0x4B, 0x4C, 0x4D,
            0x2A, 0x56, .. Enumerable.Range(0x2C, 10), 0x36, 0xE048, 0x4F, 0x50, 0x51, 0xE01C,
            0x1D, 0xE05B, 0x38, 0x39, 0xE038, 0xE05C, 0xE05D, 0xE01D, 0xE04B, 0xE050, 0xE04D, 0x52, 0x53,
        ];
        Assert.All(keys, k => Assert.True(KeyboardGeometry.IsKnown(k), $"{k:X}"));
        Assert.All(keys, k => Assert.InRange(KeyboardGeometry.Position(k).X, 0.02, 0.98));
        Assert.All(keys, k => Assert.InRange(KeyboardGeometry.Position(k).Y, 0.1, 0.9));
    }

    [Fact]
    public void The_main_block_fills_the_width_and_the_number_pad_answers_on_the_right_at_its_rows()
    {
        Assert.True(KeyboardGeometry.Position(0x29).X < 0.06);     // key left of 1
        Assert.True(KeyboardGeometry.Position(0x0E).X > 0.94);     // Backspace
        Assert.Equal(KeyboardGeometry.Position(0x02).Y, KeyboardGeometry.Position(0xE045).Y); // Num Lock row = digit row
        Assert.Equal(KeyboardGeometry.Position(0x10).Y, KeyboardGeometry.Position(0x47).Y);   // pad 7 row = Q row
        Assert.Equal(KeyboardGeometry.Position(0x1E).Y, KeyboardGeometry.Position(0x4B).Y);   // pad 4 row = A row
        Assert.Equal(KeyboardGeometry.Position(0x2C).Y, KeyboardGeometry.Position(0x4F).Y);   // pad 1 row = Z row
        Assert.Equal(KeyboardGeometry.Position(0x39).Y, KeyboardGeometry.Position(0x52).Y);   // pad 0 row = space row
        foreach (var pad in new[] { 0xE045, 0x47, 0x49, 0x4F, 0x51, 0x52, 0x53, 0xE04B, 0xE04D, 0xE048 })
            Assert.True(KeyboardGeometry.Position(pad).X >= 0.7, $"{pad:X}");
        Assert.True(KeyboardGeometry.Position(0x47).X < KeyboardGeometry.Position(0x49).X);   // 7 left of 9
        Assert.True(KeyboardGeometry.Position(0xE04B).X < KeyboardGeometry.Position(0xE04D).X); // left arrow left of right
        Assert.True(KeyboardGeometry.Column(0x10) < KeyboardGeometry.Column(0x49));           // the pad sounds high, like the right
    }

    [Fact]
    public void Spawn_limiter_allows_a_burst_then_the_steady_rate()
    {
        var limiter = new SpawnLimiter(perSecond: 8, burst: 4);
        var allowed = Enumerable.Range(0, 10).Count(_ => limiter.TryTake(T0));
        Assert.Equal(4, allowed);
        Assert.True(limiter.TryTake(T0.AddMilliseconds(130)));
    }

    [Fact]
    public void World_retires_the_oldest_things_past_the_cap_with_a_fade_and_drops_effects_when_done()
    {
        var w = new World();
        var cap = w.Limits.LiveThings;
        for (var i = 0; i < cap + 3; i++) AddThing(w, born: i);
        w.Add(new Entity { Id = w.NextId(), Role = EntityRole.Effect, Recipe = BuiltInRecipes.Burst, X = 0.5, Y = 0.5, Born = 0, Lifetime = 1 });
        w.Tick(1.5);

        // Still on screen while they fade, but no longer counted.
        Assert.Equal(cap, w.LiveThingCount);
        Assert.Equal([1L, 2, 3], w.Live.Where(e => e.IsRetiring).Select(e => e.Id));
        Assert.Empty(w.Baked);
        Assert.DoesNotContain(w.Live, e => e.Role == EntityRole.Effect);

        w.Tick(World.RetireSeconds);
        Assert.Equal([1L, 2, 3], w.Baked.Select(e => e.Id));
        Assert.DoesNotContain(w.Live, e => e.IsRetiring);
        Assert.Contains(w.Live, e => e.Id == cap + 3);   // the newest is never the one pushed out
        Assert.True(w.Dirty);
    }

    [Fact]
    public void Untouched_things_settle_to_still_and_a_touch_wakes_them()
    {
        var w = new World { Limits = CalmLimits.Toddler };
        var e = AddThing(w, born: 0);
        w.Tick(CalmLimits.Toddler.SettleSeconds / 2);
        Assert.InRange(e.Energy, 0.45, 0.55);
        Assert.True(e.Awake);
        w.Tick(CalmLimits.Toddler.SettleSeconds / 2 + 0.01);
        Assert.Equal(0, e.Energy);
        Assert.False(e.Awake);

        Assert.Null(w.Touch(0.9, 0.9, Wide));   // a miss wakes nothing
        Assert.False(e.Awake);
        Assert.Same(e, w.Touch(0.51, 0.5, Wide));
        Assert.Equal(1, e.Energy);

        Assert.True(e.Awake);
    }

    [Fact]
    public void Quiet_settles_things_faster()
    {
        var w = new World { Quiet = true };
        var e = AddThing(w, born: 0);
        w.Tick((w.Limits.SettleSeconds / 3) + 0.01);
        Assert.Equal(0, e.Energy);
    }

    [Fact]
    public void Only_the_most_recently_woken_few_move()
    {
        var w = new World { Limits = CalmLimits.Toddler };
        var things = Enumerable.Range(0, 5).Select(i => AddThing(w, born: i * 0.1)).ToList();
        w.Tick(0.6);
        Assert.Equal([things[3], things[4]], things.Where(e => e.Awake));

        w.Wake(things[0]);
        Assert.Equal([things[0], things[4]], things.Where(e => e.Awake));
    }

    [Fact]
    public void The_goodnight_puts_every_thing_to_sleep()
    {
        var w = new World { Limits = CalmLimits.BigToddler };
        for (var i = 0; i < 4; i++) AddThing(w, born: 0);
        w.Tick(0.1);
        Assert.Equal(4, w.Live.Count(e => e.Awake));
        w.Night = 0.5;
        w.Tick(0.1);
        Assert.Equal(2, w.Live.Count(e => e.Awake));
        w.Night = 1;
        w.Tick(0.1);
        Assert.DoesNotContain(w.Live, e => e.Awake);
    }

    [Fact]
    public void Calm_levels_get_busier_with_age()
    {
        CalmLimits[] levels = [CalmLimits.For(CalmLevel.Baby), CalmLimits.For(CalmLevel.Toddler), CalmLimits.For(CalmLevel.BigToddler)];
        foreach (var (calmer, busier) in levels.Zip(levels.Skip(1)))
        {
            Assert.True(calmer.LiveThings < busier.LiveThings);
            Assert.True(calmer.Moving < busier.Moving);
            Assert.True(calmer.SettleSeconds < busier.SettleSeconds);
            Assert.True(calmer.NewThingsPerSecond < busier.NewThingsPerSecond);
            Assert.True(calmer.HistoryOpacity < busier.HistoryOpacity);
            Assert.True(calmer.SessionMinutes < busier.SessionMinutes);
        }
        Assert.All(levels, l => Assert.InRange(l.MaxMotionHz, 0.1, 1));
        Assert.All(levels, l => Assert.InRange(l.CountUpTo, 1, 9));
    }

    [Fact]
    public void Effects_avoid_saturated_red()
    {
        // Bursts flash in and out; red flashes are the riskiest kind (WCAG 2.3.1).
        foreach (var r in new[] { BuiltInRecipes.Burst, BuiltInRecipes.Sparkle })
            Assert.InRange(r.Body.Hue, 20, 340);
    }

    private const double Wide = 16.0 / 9.0;

    [Fact]
    public void A_touch_lands_on_a_thing_anywhere_on_its_drawn_body_and_a_little_past_it()
    {
        var w = new World { Style = ArtStyle.Toddler };
        var e = AddThing(w, born: 0);
        var r = ThingSize.BodyRadius(e, w.Style);
        // Straight down by the drawn radius plus most of the padding still hits, on a wide screen and a tall one;
        // the old raw-fraction reach of 0.08 missed the lower part of most things.
        Assert.Same(e, w.Touch(0.5, 0.5 + r + World.TouchPadding - 0.01, Wide));
        Assert.Same(e, w.Touch(0.5 + ((r + World.TouchPadding - 0.01) / Wide), 0.5, Wide));
        Assert.Null(w.Touch(0.5, 0.5 + r + World.TouchPadding + 0.02, Wide));
        Assert.Same(e, w.Touch(0.5, 0.5 + ((r + World.TouchPadding - 0.01) * (9.0 / 16)), 9.0 / 16));
    }

    [Fact]
    public void A_touch_on_a_plants_head_lands_on_the_plant()
    {
        var w = new World { Style = ArtStyle.Toddler };
        var plant = BuiltInRecipes.Palette.First(p => p.Kind == RecipeKind.Plant && !p.Body.Shape.IsPicture());
        var e = w.Add(new Entity { Id = w.NextId(), Role = EntityRole.Thing, Recipe = plant, X = 0.5, Y = 0.9, Born = 0 });
        var r = ThingSize.BodyRadius(e, w.Style);
        Assert.Same(e, w.Touch(0.5, 0.9 - (ThingSize.StemRadii * r), Wide));   // the middle of its drawn head
        Assert.Null(w.Touch(0.5, 0.9 - (ThingSize.StemRadii * r) - r - World.TouchPadding - 0.03, Wide));
    }

    [Fact]
    public void Fingers_of_one_hand_are_one_touch_and_a_resting_hand_is_not_part_of_the_next()
    {
        var g = new TouchGrouper();
        Assert.Equal(new TouchDown(TouchKind.Tap, 1), g.Down(1, 0.40, 0.5, Wide, 10.00));
        Assert.Equal(new TouchDown(TouchKind.Joined, 2), g.Down(2, 0.45, 0.55, Wide, 10.02));
        Assert.Equal(new TouchDown(TouchKind.Joined, 3), g.Down(3, 0.50, 0.5, Wide, 10.04));
        // The hand stays down; a finger of the other hand a second later is a tap of its own, not a fourth finger.
        Assert.Equal(new TouchDown(TouchKind.Tap, 1), g.Down(4, 0.8, 0.3, Wide, 11.0));
        // Hard on its heels, far away, is a new touch answered softly.
        Assert.Equal(new TouchDown(TouchKind.Repeat, 1), g.Down(5, 0.1, 0.9, Wide, 11.2));
    }

    [Fact]
    public void A_sliding_finger_leaves_trail_points_once_it_is_past_a_wobble()
    {
        var g = new TouchGrouper();
        g.Down(1, 0.2, 0.5, Wide, 0);
        Assert.Null(g.Move(1, 0.21, 0.5, Wide));   // a wobble
        var points = 0;
        for (var x = 0.22; x <= 0.8; x += 0.01)
            if (g.Move(1, x, 0.5, Wide) is not null) points++;
        // 0.6 of the width is about 1.07 short sides: one point every TrailStep.
        Assert.InRange(points, 12, 16);
        g.Down(2, 0.25, 0.55, Wide, 0.05);   // a second finger of the same hand leaves no line of its own
        Assert.Null(g.Move(2, 0.6, 0.55, Wide));
        g.Up(1);
        Assert.Null(g.Move(1, 0.9, 0.5, Wide));
    }

    private static Entity AddThing(World w, double born, Recipe? recipe = null) =>
        w.Add(new Entity { Id = w.NextId(), Role = EntityRole.Thing, Recipe = recipe ?? BuiltInRecipes.Palette[0], X = 0.5, Y = 0.5, Born = born });

    [Fact]
    public void Every_concept_and_palette_recipe_is_in_range()
    {
        foreach (var r in BuiltInRecipes.Palette.Concat(BuiltInRecipes.Concepts.Values))
        {
            Assert.InRange(r.Body.Size, 0.1, 1.0);
            Assert.InRange(r.Body.Hue, 0, 359);
            Assert.InRange(r.Eyes, 0, 4);
        }
    }
}
