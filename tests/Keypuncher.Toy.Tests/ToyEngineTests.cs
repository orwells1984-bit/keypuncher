using Keypuncher.Audio;
using Keypuncher.Core;
using Keypuncher.Inference;
using Keypuncher.Rendering;
using Keypuncher.Language;
using Keypuncher.Storage;
using SkiaSharp;

namespace Keypuncher.Toy.Tests;

public sealed class ToyEngineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("keypuncher-tests").FullName;
    private readonly World _world = new();
    private readonly Mixer _mixer = new();
    private readonly ToyEngine _engine;
    private DateTimeOffset _clock = DateTimeOffset.UnixEpoch;

    public ToyEngineTests()
    {
        var icelandicOnly = ToySettings.Default with { LanguageWeights = new() { ["is"] = 1 } };
        _engine = new ToyEngine(_world, _mixer, new SpeechLibrary(new ClipStore(_dir), null), icelandicOnly, new Random(7));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_letter_key_shows_its_glyph_and_makes_its_family_thing()
    {
        Press(0x25, "k");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "k");
        var thing = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing);

        Press(0x25, "k");
        Assert.Equal(2, _world.Live.Count(e => e.Role == EntityRole.Thing && e.Recipe == thing.Recipe));
    }

    [Fact]
    public void The_clock_keeps_to_real_time_however_slowly_frames_come()
    {
        // At 5 frames a second each frame is 0.2 s; the clock once took only 0.1 s of it, and ran at half speed.
        for (var i = 0; i < 50; i++) _engine.Advance(0.2);
        Assert.Equal(10, _world.Time, 6);

        // A long stall (the PC asleep) moves it on by a second at most.
        _engine.Advance(3600);
        Assert.Equal(11, _world.Time, 6);
    }

    [Fact]
    public void A_word_follows_a_letter_after_a_short_pause()
    {
        Press(0x1F, "s");          // sól, ský, stjarna
        Step(0.5);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);
        Step(0.6);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.StartsWith("s", word.Text);
    }

    [Fact]
    public void Keys_without_a_word_do_not_drop_the_waiting_word()
    {
        Press(0x1F, "s");          // sól, ský, stjarna
        Step(0.3);
        Press(0x1E, "a");          // no Icelandic starter word begins with a
        Step(0.3);
        Press(0x33, ",");
        Step(0.5);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.StartsWith("s", word.Text);
    }

    [Fact]
    public void A_later_letter_with_a_word_takes_the_earlier_ones_place()
    {
        Press(0x1F, "s");
        Step(0.3);
        Press(0x23, "h");          // hús, hundur
        Step(2);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.StartsWith("h", word.Text);
    }

    [Fact]
    public void A_mash_or_a_digit_drops_the_waiting_word()
    {
        Press(0x1F, "s");
        Step(0.3);
        foreach (var scan in new[] { 0x1E, 0x1F, 0x20 })
        {
            _engine.OnKey(new KeyPress(_clock, scan, "a", false, true));
            _clock = _clock.AddMilliseconds(8);
        }
        Step(2);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);

        Press(0x1F, "s");
        Step(0.3);
        Press(0x03, "2");
        Step(2);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);
    }

    [Fact]
    public void A_word_whose_voice_is_late_is_said_once_it_is_ready()
    {
        var voice = new SlowVoice();
        var mixer = new Mixer();
        var world = new World();
        var engine = new ToyEngine(world, mixer, new SpeechLibrary(new ClipStore(_dir), voice),
            ToySettings.Default with { LanguageWeights = new() { ["en"] = 1 } }, new Random(7));
        engine.OnKey(new KeyPress(_clock, 0x1F, "s", false, true));
        engine.OnKey(new KeyPress(_clock.AddMilliseconds(80), 0x1F, "s", false, false));
        for (var t = 0.0; t < 1.0; t += 0.05) engine.Update(0.05);
        Assert.Contains(world.Live, e => e.Role == EntityRole.Word);
        Assert.False(mixer.SpeechPlaying);

        voice.Ready.Set();
        var spoke = false;
        for (var t = 0.0; t < 1.0 && !spoke; t += 0.05)
        {
            Thread.Sleep(20);
            engine.Update(0.05);
            spoke = mixer.SpeechPlaying;
        }
        Assert.True(spoke);
    }

    [Fact]
    public void A_digit_counts_things_one_at_a_time()
    {
        Press(0x04, "3");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "3");
        Assert.Equal(1, _world.LiveThingCount);   // the first one appears at once
        Step(0.6);
        Assert.Equal(2, _world.LiveThingCount);
        Step(0.6);
        Assert.Equal(3, _world.LiveThingCount);
        Step(2);
        Assert.Equal(3, _world.LiveThingCount);
    }

    [Fact]
    public void The_accent_key_sparkles_and_then_accents_the_vowel()
    {
        _engine.OnKey(new KeyPress(_clock, 0x28, "´", true, true));
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Effect);
        _engine.OnKey(new KeyPress(_clock, 0x28, "´", true, false));
        Step(0.2);
        Press(0x18, "o");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "ó");
    }

    [Fact]
    public void A_palm_mash_makes_one_burst_not_five_letters()
    {
        foreach (var scan in new[] { 0x1E, 0x1F, 0x20, 0x21, 0x22 })
        {
            _engine.OnKey(new KeyPress(_clock, scan, "a", false, true));
            _clock = _clock.AddMilliseconds(8);
        }
        Assert.Single(_world.Live, e => e.Role == EntityRole.Letter);   // only the first key spoke
        Assert.Single(_world.Live, e => e.Recipe == BuiltInRecipes.Burst);
    }

    [Fact]
    public void Grown_up_gate_needs_the_chord_and_then_the_word()
    {
        var opened = 0;
        _engine.GrownUpRequested += () => opened++;

        Type("lamp");
        Assert.Equal(0, opened);

        _engine.OnKey(new KeyPress(_clock, 0x10, "q", false, true, Ctrl: true, Shift: true));
        var word = _engine.Gate.Challenge!;
        Assert.NotNull(word);
        Type("xx" + word);
        Assert.Equal(1, opened);
        Assert.Null(_engine.Gate.Challenge);
    }

    [Fact]
    public void Holding_Esc_for_three_seconds_also_shows_the_challenge()
    {
        _engine.OnKey(new KeyPress(_clock, 0x01, null, false, true));
        for (var ms = 500; ms <= 2500; ms += 500)
            _engine.OnKey(new KeyPress(_clock.AddMilliseconds(ms), 0x01, null, false, true));
        Assert.Null(_engine.Gate.Challenge);

        _engine.OnKey(new KeyPress(_clock.AddMilliseconds(3050), 0x01, null, false, true));
        Assert.NotNull(_engine.Gate.Challenge);
    }

    [Fact]
    public void Tapping_Esc_does_not_add_up_to_a_hold()
    {
        for (var i = 0; i < 10; i++)
        {
            _engine.OnKey(new KeyPress(_clock, 0x01, null, false, true));
            _clock = _clock.AddMilliseconds(400);
            _engine.OnKey(new KeyPress(_clock, 0x01, null, false, false));
        }
        Assert.Null(_engine.Gate.Challenge);
    }

    [Fact]
    public void Holding_Esc_fills_a_cue_that_a_tap_never_shows()
    {
        var gate = _engine.Gate;
        _engine.OnKey(new KeyPress(_clock, 0x01, null, false, true));
        Assert.Equal((0, 0), gate.EscCue(_clock.AddMilliseconds(300)));   // a tap's worth of hold: nothing shows

        for (var ms = 33; ms <= 1500; ms += 33)
            _engine.OnKey(new KeyPress(_clock.AddMilliseconds(ms), 0x01, null, false, true));
        var (progress, opacity) = gate.EscCue(_clock.AddMilliseconds(1500));
        Assert.Equal(0.5, progress, 3);
        Assert.Equal(1, opacity, 3);

        // Auto-repeat stopped with no key-up seen: the cue goes rather than sit in the corner.
        Assert.Equal((0, 0), gate.EscCue(_clock.AddMilliseconds(2200)));

        for (var ms = 1533; ms <= 3050; ms += 33)
            _engine.OnKey(new KeyPress(_clock.AddMilliseconds(ms), 0x01, null, false, true));
        Assert.NotNull(gate.Challenge);
        Assert.Equal((0, 0), gate.EscCue(_clock.AddMilliseconds(3050)));  // the word is up; the ring is done

        _engine.OnKey(new KeyPress(_clock.AddMilliseconds(3100), 0x01, null, false, false));
        Assert.Equal((0, 0), gate.EscCue(_clock.AddMilliseconds(3100)));
    }

    [Fact]
    public void Grown_up_challenge_expires()

    {
        _engine.OnKey(new KeyPress(_clock, 0x10, "q", false, true, Ctrl: true, Shift: true));
        var word = _engine.Gate.Challenge!;
        Step(GrownUpGate.Timeout + 1);
        var opened = 0;
        _engine.GrownUpRequested += () => opened++;
        Type(word);
        Assert.Equal(0, opened);
    }

    [Fact]
    public async Task Recorded_clip_is_spoken_and_missing_letter_stays_quiet()
    {
        var clips = new ClipStore(_dir);
        clips.Save(new ClipId("is", ClipKind.Letter, "m"), s => WavFile.Write(s, Enumerable.Repeat(0.3f, 4800).ToArray(), 48000));
        var speech = new SpeechLibrary(clips, new SilentVoice());
        await speech.PreloadAsync([new ClipId("is", ClipKind.Letter, "m")]);
        Assert.NotNull(speech.TryGet(new ClipId("is", ClipKind.Letter, "m"), null));
        Assert.Null(speech.TryGet(new ClipId("is", ClipKind.Letter, "n"), null));
    }

    [Fact]
    public void World_survives_a_save_and_load()
    {
        Press(0x25, "k");
        Press(0x04, "3");
        Step(2);
        var path = Path.Combine(_dir, "world.db");
        using (var store = new WorldStore(path)) store.Save(_world);
        Assert.False(_world.Dirty);

        var loaded = new World();
        using (var store = new WorldStore(path)) store.Load(loaded);
        Assert.Equal(_world.LiveThingCount, loaded.LiveThingCount);
        Assert.Equal(_world.Time, loaded.Time, 6);
        Assert.Equal(
            _world.Live.Where(e => e.IsPersistent).Select(e => e.Recipe!.Name),
            loaded.Live.Select(e => e.Recipe!.Name));
        Assert.True(loaded.NextId() > _world.Live.Max(e => e.Id));
    }

    [Fact]
    public void A_key_on_a_restyled_family_says_so_once_and_the_families_count_their_uses()
    {
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin" };
        Assert.True(_world.Families.Restyle(0, puffin, 1));   // 0x26 (L) is family 0
        var shown = new List<(int, string)>();
        _engine.RestyledShown += (slot, recipe) => shown.Add((slot, recipe.Name));

        Press(0x26, "l");
        Assert.Equal([(0, "puffin")], shown);
        Assert.Equal(1, _world.Families.Uses(0));
        Press(0x25, "k");   // another family, not restyled
        Assert.Single(shown);
        Assert.Equal(1, _world.Families.Uses(_world.Families.SlotOf(0x25)));
    }

    [Fact]
    public void A_key_makes_its_restyled_family_and_the_change_is_saved()
    {
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin", Body = BuiltInRecipes.Animals.Bird.Body with { Hue = 0 } };
        Assert.True(_world.Families.Restyle(0, puffin, 1));   // 0x26 (L) is family 0
        Assert.True(_world.Dirty);
        Press(0x26, "l");
        Assert.Same(puffin, Assert.Single(_world.Live, e => e.Role == EntityRole.Thing).Recipe);

        var path = Path.Combine(_dir, "families.db");
        using (var store = new WorldStore(path)) store.Save(_world);
        var loaded = new World();
        using (var store = new WorldStore(path)) store.Load(loaded);
        Assert.Equal("puffin", loaded.Families[0].Name);
        Assert.Equal(1, loaded.Families.ChangedAt(0));
        Assert.Null(loaded.Families.ChangedAt(1));

        loaded.Clear();
        Assert.Same(BuiltInRecipes.Palette[0], loaded.Families[0]);
    }

    [Fact]
    public void Renderer_draws_a_busy_world()
    {
        foreach (var (scan, ch) in new[] { (0x25, "k"), (0x04, "3"), (0x1F, "s"), (0x2C, "z"), (0x16, "u") })
        {
            Press(scan, ch);
            Step(0.4);
        }
        using var renderer = new SceneRenderer(Fonts.LoadAndika());
        using var surface = SKSurface.Create(new SKImageInfo(640, 360));
        renderer.Draw(surface.Canvas, 640, 360, _world, "Grown-up? Type: lamp");
        using var pixels = surface.Snapshot().PeekPixels();
        Assert.NotEqual(pixels.GetPixelColor(10, 10), pixels.GetPixelColor(320, 300));
    }

    [Fact]
    public void Presses_faster_than_the_calm_rate_wake_the_newest_thing_instead_of_adding()
    {
        _engine.Settings = _engine.Settings with { Calm = CalmLevel.Baby, SayWords = false };
        Press(0x25, "k");
        var first = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing);
        Step(CalmLimits.Baby.SettleSeconds + 1);
        Assert.Equal(0, first.Energy);
        Assert.False(first.Awake);

        Press(0x25, "k");   // seconds later: allowed
        Press(0x25, "k");   // 0.16 s later: too soon
        var things = _world.Live.Where(e => e.Role == EntityRole.Thing).ToList();
        Assert.Equal(2, things.Count);
        Assert.True(things[1].Awake);
        Assert.Equal(2, _world.Live.Count(e => e.Role == EntityRole.Letter));   // still says and shows every letter
    }

    [Fact]
    public void A_press_too_soon_far_from_everything_sparkles_at_its_key_and_wakes_nothing_far_away()
    {
        _engine.Settings = _engine.Settings with { Calm = CalmLevel.Baby, SayWords = false };
        Press(0x10, "q");   // far left, top
        var first = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing);
        Step(CalmLimits.Baby.SettleSeconds + 1);
        Press(0x10, "q");   // allowed: a second thing by Q
        Press(0x32, "m");   // too soon, bottom right of the letters, nothing near it
        Assert.Equal(0, first.Energy);
        var sparkle = Assert.Single(_world.Live, e => e.Recipe == BuiltInRecipes.Sparkle);
        Assert.InRange(sparkle.X, KeyboardGeometry.Position(0x32).X - 0.001, KeyboardGeometry.Position(0x32).X + 0.001);
    }

    [Fact]
    public void Things_appear_at_their_keys_place_digits_and_number_pad_too()
    {
        _engine.Settings = _engine.Settings with { SayWords = false };
        foreach (var (scan, ch) in new[] { (0x10, "q"), (0x32, "m"), (0x02, "1"), (0x4F, "1") })
        {
            var before = _world.Live.Where(e => e.Role == EntityRole.Thing).ToHashSet();
            Press(scan, ch);
            var made = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing && !before.Contains(e));
            Assert.InRange(made.X, KeyboardGeometry.Position(scan).X - 0.03, KeyboardGeometry.Position(scan).X + 0.03);
            Step(3);
        }
        var q = _world.Live.First(e => e.Role == EntityRole.Thing);
        var digit = _world.Live.Where(e => e.Role == EntityRole.Thing).ElementAt(2);
        if (q.Recipe!.Kind != RecipeKind.Plant && digit.Recipe!.Kind != RecipeKind.Plant) Assert.True(digit.Y < q.Y + 0.05);
    }

    /// <summary>In run 16 (2026-11-22) a dog came up on a bean and a sheep on an apple: two neighbouring keys put their
    /// things in the same place. The second is moved, up or down first, until it is clear of the first.</summary>
    [Fact]
    public void A_thing_by_a_neighbouring_key_comes_up_clear_of_the_one_already_there()
    {
        _engine.Settings = _engine.Settings with { SayWords = false };
        Press(0x10, "q");
        Step(3);
        var first = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing);
        Press(0x11, "w");
        var second = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing && e != first);

        var apart = Math.Sqrt(Math.Pow((second.X - first.X) * 16 / 9, 2) + Math.Pow(second.Y - first.Y, 2));
        Assert.True(apart >= ToyEngine.ClearRadius, $"only {apart:0.000} apart");
        Assert.InRange(second.X, KeyboardGeometry.Position(0x11).X - 0.15, KeyboardGeometry.Position(0x11).X + 0.15);
    }

    private void ThingWords(params (string Slug, string Word)[] words)
    {
        IReadOnlyDictionary<string, string> icelandic = words.ToDictionary(w => w.Slug, w => w.Word);
        IReadOnlyDictionary<string, string> none = new Dictionary<string, string>();
        _engine.ThingWords = language => language == "is" ? icelandic : none;
    }

    /// <summary>Makes the key with this scan code make puffins, as if the director had chosen them.</summary>
    private Recipe PuffinOn(int scan)
    {
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin" };
        var slot = _world.Families.SlotOf((uint)scan);
        Assert.True(_world.Families.Restyle(slot, puffin, 1), $"the key {scan:X} is one of the keys the director may restyle");
        return puffin;
    }

    /// <summary>A letter key whose family the director may restyle.</summary>
    private int RestylableKey() => Enumerable.Range(0x10, 10).Concat(Enumerable.Range(0x1E, 9)).First(s => KeyFamilies.CanRestyle(_world.Families.SlotOf((uint)s)));

    [Fact]
    public void A_thing_with_a_word_of_the_grown_ups_is_named_when_the_director_shows_it()
    {
        ThingWords(("puffin", "lundi"));
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "Puffin" };

        _engine.Show(puffin);

        var thing = Assert.Single(_world.Live, e => e.Role == EntityRole.Thing);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.Equal("lundi", word.Text);
        Assert.InRange(word.X, thing.X - 0.001, thing.X + 0.001);

        // A thing without a word comes as before, with no label.
        _engine.Show(BuiltInRecipes.Palette[1] with { Name = "hedgehog" });
        Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
    }

    [Fact]
    public void A_thing_the_director_shows_again_is_named_once_a_session_and_again_in_another_language()
    {
        ThingWords(("puffin", "lundi"));
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin" };
        int Words() => _world.Live.Count(e => e.Role == EntityRole.Word);

        _engine.Show(puffin);
        _engine.Show(puffin);
        Assert.Equal(1, Words());

        // The session moves to English and back: what was named in the language that went counts no longer.
        _engine.Settings = _engine.Settings with { LanguageWeights = new() { ["en"] = 1 } };
        _engine.Settings = _engine.Settings with { LanguageWeights = new() { ["is"] = 1 } };
        Assert.Equal("is", _engine.SessionLanguage);
        _engine.Show(puffin);
        Assert.Equal(2, Words());

        _engine.StartSession();
        var before = Words();
        _engine.Show(puffin);
        Assert.Equal(before + 1, Words());
    }

    [Fact]
    public void A_thing_is_not_named_when_such_words_are_switched_off_or_the_session_is_in_another_language()
    {
        ThingWords(("puffin", "lundi"));
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin" };
        _engine.Settings = _engine.Settings with { SayThingWords = false };
        _engine.Show(puffin);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);

        _engine.Settings = _engine.Settings with { SayThingWords = true, LanguageWeights = new() { ["en"] = 1 } };
        Assert.Equal("en", _engine.SessionLanguage);
        _engine.Show(puffin);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);
    }

    [Fact]
    public void A_keys_thing_is_named_after_a_pause_the_first_time_it_appears_in_a_session()
    {
        ThingWords(("puffin", "lundi"));
        var key = RestylableKey();
        PuffinOn(key);

        Press(key, "s");           // s has words of its own (sól, ský, stjarna); the puffin's goes first
        Step(0.5);
        Assert.DoesNotContain(_world.Live, e => e.Role == EntityRole.Word);
        Step(0.6);
        Assert.Equal("lundi", Assert.Single(_world.Live, e => e.Role == EntityRole.Word).Text);

        // Named once: the next press brings the letter's own word again.
        Step(5);
        Press(key, "s");
        Step(1.2);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.StartsWith("s", word.Text);

        // A new session names it again.
        Step(5);
        _engine.StartSession();
        Press(key, "s");
        Step(1.2);
        Assert.Equal("lundi", Assert.Single(_world.Live, e => e.Role == EntityRole.Word).Text);
    }

    [Fact]
    public void A_letter_can_bring_a_grown_ups_word_for_a_thing_a_key_makes()
    {
        // No Icelandic starter word begins with a, so the monkey's word is the only one a can bring.
        var other = Enumerable.Range(0, BuiltInRecipes.InventedFamilies).First(slot => slot != _world.Families.SlotOf(0x1E));
        var monkey = BuiltInRecipes.Palette[0] with { Name = "monkey" };
        Assert.True(_world.Families.Restyle(other, monkey, 1));
        ThingWords(("monkey", "api"), ("teapot", "askja"));   // no key makes a teapot, so there is nothing to draw for it

        Press(0x1E, "a");
        Step(1.2);

        Assert.Equal("api", Assert.Single(_world.Live, e => e.Role == EntityRole.Word).Text);
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Thing && e.Recipe == monkey);
    }

    [Fact]
    public void A_grown_ups_word_for_a_starter_thing_takes_the_place_of_the_toys()
    {
        ThingWords(("cat", "alda"));
        _engine.Settings = _engine.Settings with { SayThingWords = false };   // a correction to a starter word always counts

        Press(0x1E, "a");
        Step(1.2);

        Assert.Equal("alda", Assert.Single(_world.Live, e => e.Role == EntityRole.Word).Text);
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Thing && e.Recipe == BuiltInRecipes.Concepts["cat"]);
    }

    [Fact]
    public void A_words_picture_comes_up_above_its_letters_key()
    {
        Press(0x23, "h");          // hús, hundur
        Step(1.2);
        var word = Assert.Single(_world.Live, e => e.Role == EntityRole.Word);
        Assert.InRange(word.X, KeyboardGeometry.Position(0x23).X - 0.001, KeyboardGeometry.Position(0x23).X + 0.001);
    }

    [Fact]
    public void A_burst_of_presses_stays_under_the_live_cap()
    {
        _engine.Settings = _engine.Settings with { Calm = CalmLevel.Baby };
        for (var i = 0; i < 40; i++)
        {
            Press(0x10 + (i % 10), "q");
            Step(1.5);
        }
        Assert.Equal(CalmLimits.Baby.LiveThings, _world.LiveThingCount);
        Assert.True(_world.Live.Count(e => e.Awake) <= CalmLimits.Baby.Moving);
        Assert.NotEmpty(_world.Baked);
    }

    [Fact]
    public void A_digit_above_the_calm_limit_makes_one_thing()
    {
        _engine.Settings = _engine.Settings with { Calm = CalmLevel.Baby };
        Press(0x06, "5");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "5");
        Step(4);
        Assert.Equal(1, _world.LiveThingCount);

        Press(0x04, "3");
        Step(2);
        Assert.Equal(4, _world.LiveThingCount);
    }

    [Fact]
    public void Mashes_close_together_make_one_burst()
    {
        Mash(0x1E);
        Step(0.2);
        Mash(0x2C);
        Assert.Single(_world.Live, e => e.Recipe == BuiltInRecipes.Burst);
        Step(1);
        Mash(0x1E);
        Assert.Equal(2, _world.Live.Count(e => e.Recipe == BuiltInRecipes.Burst));
    }

    [Fact]
    public void A_touch_is_felt_as_a_soft_buzz_but_mashing_never_becomes_a_rattle()
    {
        var buzzes = new List<double>();
        _engine.Buzzed += buzzes.Add;
        _engine.OnFingerDown(1, 0.2, 0.3, 16.0 / 9);
        _engine.OnFingerUp(1);
        Assert.Equal([ToyEngine.BuzzMedium], buzzes);

        // Ten quick taps in one second: at most one buzz every BuzzGap.
        for (var i = 0; i < 10; i++)
        {
            Step(0.1);
            _engine.OnFingerDown(10 + i, 0.1 + (i * 0.08), 0.6, 16.0 / 9);
            _engine.OnFingerUp(10 + i);
        }
        Assert.InRange(buzzes.Count, 2, 1 + (int)Math.Ceiling(1.0 / ToyEngine.BuzzGap));
        Assert.All(buzzes, b => Assert.InRange(b, 0, ToyEngine.BuzzStrong));
    }

    [Fact]
    public void No_buzz_when_a_grown_up_turned_it_off_or_the_toy_is_asleep()
    {
        var buzzes = new List<double>();
        _engine.Buzzed += buzzes.Add;
        _engine.Settings = _engine.Settings with { Vibrate = false };
        _engine.OnFingerDown(1, 0.2, 0.3, 16.0 / 9);
        Assert.Empty(buzzes);

        _engine.Settings = _engine.Settings with { Vibrate = true, SessionMinutes = 1 };
        PlayFor(59);
        Step(ToyEngine.PauseBeforeGoodnight + 2);
        Assert.True(_engine.IsAsleep);
        buzzes.Clear();
        Step(1);
        _engine.OnFingerDown(2, 0.5, 0.5, 16.0 / 9);
        Assert.Empty(buzzes);
    }

    [Fact]
    public void Nobody_is_playing_after_two_minutes_without_a_press_until_the_next_one()
    {
        Press(0x1F, "s");
        Step(ToyEngine.NobodyPlayingAfter - 1);
        Assert.False(_engine.NobodyPlaying);
        Step(2);
        Assert.True(_engine.NobodyPlaying);
        Press(0x1F, "s");
        Assert.False(_engine.NobodyPlaying);
    }

    [Fact]
    public void The_session_ends_with_a_goodnight_and_a_new_session_wakes_up()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 1 };
        PlayFor(59);
        Assert.False(_engine.IsAsleep);
        Step(ToyEngine.PauseBeforeGoodnight + 2);
        Assert.True(_engine.IsAsleep);
        Step(ToyEngine.GoodnightSeconds);
        Assert.Equal(1, _world.Night);

        var before = _world.Live.Count;
        Press(0x1F, "s");
        Assert.Equal(before, _world.Live.Count);   // only a soft note
        Assert.DoesNotContain(_world.Live, e => e.Awake);

        _engine.StartSession();
        Assert.False(_engine.IsAsleep);
        Assert.Equal(0, _world.Night);
        Press(0x1F, "s");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "s");
    }

    [Fact]
    public void The_goodnight_waits_for_a_pause()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 1 };
        for (var i = 0; i < 70; i++)
        {
            Press(0x25, "k");
            Step(1);
        }
        Assert.False(_engine.IsAsleep);   // still playing ten seconds after time was up
        Assert.True(_engine.IsWindingDown);
        Assert.True(_world.Quiet);

        Step(ToyEngine.PauseBeforeGoodnight - 1);
        Assert.False(_engine.IsAsleep);
        Step(1.5);
        Assert.True(_engine.IsAsleep);
    }

    [Fact]
    public void The_goodnight_stops_waiting_after_a_few_minutes()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 1 };
        PlayFor(59);
        var pressedFor = 0.0;
        while (!_engine.IsAsleep && pressedFor < 600)
        {
            Press(0x25, "k");
            Step(1);
            pressedFor++;
        }
        Assert.True(_engine.IsAsleep);
        Assert.InRange(pressedFor, ToyEngine.MaxWindDown, ToyEngine.MaxWindDown + 3);
    }

    [Fact]
    public void A_toy_left_alone_does_not_use_up_the_play_time()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 1 };
        Press(0x25, "k");
        Step(30 * 60);
        Assert.False(_engine.IsAsleep);
        Assert.False(_engine.IsWindingDown);

        PlayFor(30);
        Assert.False(_engine.IsWindingDown);   // 20 s after the first press, then 30 s: the quiet half hour did not count
        PlayFor(14);
        Assert.True(_engine.IsWindingDown);
    }

    [Fact]
    public void After_a_goodnight_a_long_rest_wakes_the_toy_on_the_next_press()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 1 };
        PlayFor(60);
        Step(ToyEngine.PauseBeforeGoodnight + ToyEngine.GoodnightSeconds + 1);
        Assert.True(_engine.IsAsleep);

        Step(30);
        Press(0x1F, "s");
        Assert.True(_engine.IsAsleep);   // pressing on through the night keeps it asleep

        Step(60);
        Press(0x1F, "s");
        Assert.False(_engine.IsAsleep);
        Assert.Equal(0, _world.Night);
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "s");
    }

    [Fact]
    public void A_session_keeps_one_language()
    {
        var engine = MixedLanguageEngine(new Random(1));
        var seen = new HashSet<string>();
        for (var session = 0; session < 40; session++)
        {
            engine.StartSession();
            seen.Add(engine.SessionLanguage);
        }
        Assert.Equal(3, seen.Count);   // all three come up over many sessions...

        engine.StartSession();
        var language = engine.SessionLanguage;
        for (var i = 0; i < 30; i++)
        {
            engine.OnKey(new KeyPress(_clock, 0x24, "j", false, true));
            engine.OnKey(new KeyPress(_clock = _clock.AddMilliseconds(80), 0x24, "j", false, false));
            _clock = _clock.AddMilliseconds(400);
            engine.Update(0.5);
        }
        Assert.Equal(language, engine.SessionLanguage);   // ...but never within one
        var expected = KeyMeanings.ApplyCase(KeyMeanings.For(language, "j")!.Display, upperCase: false);
        Assert.All(engine.World.Live.Where(e => e.Role == EntityRole.Letter), e => Assert.Equal(expected, e.Text));
    }

    [Fact]
    public void Turning_a_language_off_moves_the_session_to_another()
    {
        var engine = MixedLanguageEngine(new Random(3));
        var current = engine.SessionLanguage;
        var weights = new Dictionary<string, double>(engine.Settings.LanguageWeights) { [current] = 0 };
        engine.Settings = engine.Settings with { LanguageWeights = weights };
        Assert.NotEqual(current, engine.SessionLanguage);
        Assert.True(weights[engine.SessionLanguage] > 0);
    }

    [Fact]
    public void Test_mode_makes_the_director_go_flat_out_with_no_goodnight_and_shows_each_new_thing()
    {
        var test = ToySettings.Default with { Calm = CalmLevel.Baby, DirectorTest = true };
        Assert.Equal((0.0, 0.0, 3.0), (test.Limits.RestyleMinutes, test.Limits.SceneMinutes, test.Limits.SceneFadeSeconds));
        Assert.Null(test.SessionLength);
        Assert.Equal(CalmLimits.Baby.LiveThings, test.Limits.LiveThings);
        Assert.Equal(CalmLimits.Baby, (test with { DirectorTest = false }).Limits);

        _engine.Settings = test;
        Assert.Equal(0, _world.Limits.SceneMinutes);
        var hedgehog = BuiltInRecipes.Palette[0] with { Name = "hedgehog" };
        _engine.Show(hedgehog);
        Assert.Contains(_world.Live, e => e.Recipe == hedgehog);
    }

    [Fact]
    public void A_thing_the_director_has_just_chosen_is_shown_once_on_its_own_and_counts_as_shown()
    {
        var puffin = BuiltInRecipes.Animals.Bird with { Name = "puffin" };
        Assert.True(_world.Families.Restyle(0, puffin, 1));
        var shown = new List<(int, string)>();
        _engine.RestyledShown += (slot, recipe) => shown.Add((slot, recipe.Name));

        _engine.Show(puffin);
        Assert.Same(puffin, Assert.Single(_world.Live, e => e.Role == EntityRole.Thing).Recipe);
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Effect);   // a little burst, so it is noticed
        Assert.Equal([(0, "puffin")], shown);

        // A thing that is not a restyled family (the test-mode hedgehog, say) is shown but not logged as one.
        _engine.Show(BuiltInRecipes.Palette[1] with { Name = "hedgehog" });
        Assert.Single(shown);
    }

    [Fact]
    public void Letters_are_small_by_default()
    {
        Assert.False(ToySettings.Default.UpperCase);
        _engine.Settings = _engine.Settings with { UpperCase = true };
        Press(0x25, "k");
        Assert.Contains(_world.Live, e => e.Role == EntityRole.Letter && e.Text == "K");
    }

    [Theory]
    [InlineData("sun")]
    [InlineData("moon")]
    [InlineData("house")]
    public void Things_that_are_not_alive_have_no_face(string concept) =>
        Assert.Equal(0, BuiltInRecipes.Concepts[concept].Eyes);

    [Fact]
    public void Every_starter_word_has_its_own_picture() =>
        Assert.All(StarterConcepts.All, c => Assert.True(BuiltInRecipes.Concepts.ContainsKey(c.Id), c.Id));

    [Theory]
    [InlineData("cat")]
    [InlineData("dog")]
    [InlineData("cow")]
    [InlineData("elephant")]
    [InlineData("rex")]
    [InlineData("stegosaurus")]
    [InlineData("whale")]
    [InlineData("octopus")]
    [InlineData("starfish")]
    public void An_animal_word_shows_the_real_animal(string concept)
    {
        var recipe = BuiltInRecipes.Concepts[concept];
        Assert.True(recipe.Body.Shape.IsAnimal());
        Assert.Equal(RecipeKind.Creature, recipe.Kind);
        Assert.True(recipe.Eyes > 0);
    }

    [Fact]
    public void Keys_can_make_every_animal() =>
        Assert.All(BuiltInRecipes.Animals.All, a => Assert.Contains(a, BuiltInRecipes.Palette));

    [Fact]
    public void Session_zero_never_says_goodnight()
    {
        _engine.Settings = _engine.Settings with { SessionMinutes = 0 };
        Assert.Null(_engine.Settings.SessionLength);
        Step(20 * 60);
        Assert.False(_engine.IsAsleep);
    }

    [Fact]
    public void Calm_level_sets_the_world_limits()
    {
        Assert.Equal(CalmLimits.Toddler, _world.Limits);
        _engine.Settings = _engine.Settings with { Calm = CalmLevel.BigToddler };
        Assert.Equal(CalmLimits.BigToddler, _world.Limits);
        Assert.Equal(TimeSpan.FromMinutes(15), _engine.Settings.SessionLength);
    }

    [Fact]
    public void Settings_from_before_calm_levels_load_as_toddler()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "LanguageWeights": { "is": 1 }, "UpperCase": false, "Volume": 0.3, "SayWords": true }""");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal(CalmLevel.Toddler, loaded.Calm);
        Assert.Null(loaded.SessionMinutes);
        Assert.False(loaded.UpperCase);
        Assert.True(loaded.RecordPlay);   // settings saved before the switch existed record play
        Assert.True(loaded.SayThingWords);

        var store = new SettingsStore(path);
        store.Save(loaded with { Calm = CalmLevel.Baby, SessionMinutes = 0 });
        Assert.Contains("\"Baby\"", File.ReadAllText(path));
        var again = store.Load();
        Assert.Equal(CalmLevel.Baby, again.Calm);
        Assert.Equal(0, again.SessionMinutes);
    }

    [Fact]
    public void History_is_drawn_faintly()
    {
        var bare = new World();
        var history = new World();
        var thing = new Entity { Id = 1, Role = EntityRole.Thing, Recipe = BuiltInRecipes.Palette[9], X = 0.5, Y = 0.4, Born = 0, Scale = 2 };
        history.Load(100, [], [thing]);
        var live = new World();
        live.Load(100, [new Entity { Id = 1, Role = EntityRole.Thing, Recipe = BuiltInRecipes.Palette[9], X = 0.5, Y = 0.4, Born = 0, Scale = 2 }], []);

        var empty = Render(bare);
        var faint = Render(history);
        var full = Render(live);
        var faintDelta = Delta(empty, faint);
        var fullDelta = Delta(empty, full);
        Assert.InRange(faintDelta, 1, fullDelta * 0.5);
    }

    [Fact]
    public void History_is_a_pale_ghost_with_no_dark_outlines()
    {
        // Dark outlines piled up in the background were what made the screen look busy, so even right
        // on top of a retired thing no pixel may differ much from the bare sky.
        var bare = RenderAll(new World());
        var history = new World();
        history.Load(100, [], [Thing(1, BuiltInRecipes.Palette[0], 0.5, 0.4)]);
        var ghost = RenderAll(history);
        var worst = Enumerable.Range(0, bare.Length).Max(i => Delta(bare[i], ghost[i]));
        Assert.InRange(worst, 1, 40);
    }

    [Fact]
    public void Only_the_last_few_retired_things_are_drawn_and_older_ones_fade_more()
    {
        var shown = CalmLimits.Toddler.HistoryShown;
        // One more than are shown, spread across the screen, oldest on the left.
        var baked = Enumerable.Range(0, shown + 1)
            .Select(i => Thing(i + 1, BuiltInRecipes.Palette[0], 0.08 + (i * 0.84 / shown), 0.3))
            .ToList();
        var world = new World { Limits = CalmLimits.Toddler };
        world.Load(100, [], baked);
        var bare = RenderAll(new World());
        var ghost = RenderAll(world);
        int At(Entity e) => Delta(bare[Index(e.X, e.Y)], ghost[Index(e.X, e.Y)]);

        Assert.Equal(0, At(baked[0]));            // past the cap: not drawn at all
        Assert.True(At(baked[1]) < At(baked[^1])); // oldest shown is fainter than the newest
        Assert.True(At(baked[^1]) > 0);
    }

    private static Entity Thing(long id, Recipe recipe, double x, double y) =>
        new() { Id = id, Role = EntityRole.Thing, Recipe = recipe, X = x, Y = y, Born = 0 };

    private static int Index(double x, double y) => ((int)(y * 300) * 400) + (int)(x * 400);

    private static SKColor[] RenderAll(World world)
    {
        using var renderer = new SceneRenderer(Fonts.LoadAndika());
        using var surface = SKSurface.Create(new SKImageInfo(400, 300));
        renderer.Draw(surface.Canvas, 400, 300, world);
        using var bitmap = SKBitmap.FromImage(surface.Snapshot());
        return bitmap.Pixels;
    }

    private static SKColor Render(World world)
    {
        using var renderer = new SceneRenderer(Fonts.LoadAndika());
        using var surface = SKSurface.Create(new SKImageInfo(400, 300));
        renderer.Draw(surface.Canvas, 400, 300, world);
        using var pixels = surface.Snapshot().PeekPixels();
        return pixels.GetPixelColor(200, 120);
    }

    private static int Delta(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);

    private void Mash(int firstScan)
    {
        for (var i = 0; i < 5; i++)
        {
            _engine.OnKey(new KeyPress(_clock, firstScan + i, null, false, true));
            _clock = _clock.AddMilliseconds(8);
        }
        for (var i = 0; i < 5; i++)
            _engine.OnKey(new KeyPress(_clock, firstScan + i, null, false, false));
    }

    private ToyEngine MixedLanguageEngine(Random random) =>
        new(new World(), new Mixer(), new SpeechLibrary(new ClipStore(_dir), null),
            ToySettings.Default with { LanguageWeights = new() { ["is"] = 0.4, ["en"] = 0.3, ["bg"] = 0.3 } }, random);

    [Fact]
    public void Animals_sometimes_make_their_noise_but_not_every_time()
    {
        var (engine, calls) = CallingEngine(ToySettings.Default);
        var (x, y) = TouchFor(AnimalCalls.HasCall);
        for (var i = 0; i < 60; i++)
        {
            engine.OnTouch(x, y, 1);
            StepEngine(engine, CalmLimits.Toddler.CallGapSeconds + 1);
        }
        Assert.InRange(calls.Count, 8, 35); // about one in three
    }

    [Fact]
    public void Animal_noises_keep_the_calm_levels_gap()
    {
        var (engine, calls) = CallingEngine(ToySettings.Default with { Calm = CalmLevel.Baby });
        var times = new List<double>();
        engine.AnimalCalled += _ => times.Add(engine.World.Time);
        var (x, y) = TouchFor(AnimalCalls.HasCall);
        for (var i = 0; i < 200; i++)
        {
            engine.OnTouch(x, y, 1);
            StepEngine(engine, 0.5);
        }
        Assert.NotEmpty(calls);
        Assert.All(times.Zip(times.Skip(1)), p => Assert.True(p.Second - p.First >= CalmLimits.Baby.CallGapSeconds - 1e-6));
    }

    [Fact]
    public void Animals_with_no_known_noise_and_switched_off_noises_stay_quiet()
    {
        var (quiet, none) = CallingEngine(ToySettings.Default);
        var (sx, sy) = TouchFor(s => s.IsAnimal() && !AnimalCalls.HasCall(s));
        var (off, offCalls) = CallingEngine(ToySettings.Default with { AnimalNoises = false });
        var (x, y) = TouchFor(AnimalCalls.HasCall);
        for (var i = 0; i < 40; i++)
        {
            quiet.OnTouch(sx, sy, 1);
            off.OnTouch(x, y, 1);
            StepEngine(quiet, 7);
            StepEngine(off, 7);
        }
        Assert.Empty(none);
        Assert.Empty(offCalls);
    }

    [Fact]
    public void An_animal_with_a_call_of_its_own_makes_it_even_when_its_drawing_has_none()
    {
        var (engine, calls) = CallingEngine(ToySettings.Default);
        var (x, y) = TouchFor(s => s.IsAnimal() && !AnimalCalls.HasCall(s));
        var recipe = RecipeAt(x, y);
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "calls")).FullName;
        WriteTone(Path.Combine(folder, Slugs.For(recipe.Name) + ".wav"), 22050, 1.0);
        engine.ThingCalls = new ThingCalls(folder);
        for (var i = 0; i < 40 && calls.Count == 0; i++)
        {
            engine.OnTouch(x, y, 1);
            StepEngine(engine, 7);
        }
        Assert.Contains(recipe.Body.Shape, calls);
    }

    [Fact]
    public void An_animal_without_a_call_file_keeps_the_call_its_drawing_makes()
    {
        var (engine, calls) = CallingEngine(ToySettings.Default);
        engine.ThingCalls = new ThingCalls(Directory.CreateDirectory(Path.Combine(_dir, "no-calls")).FullName);
        var (x, y) = TouchFor(AnimalCalls.HasCall);
        for (var i = 0; i < 40 && calls.Count == 0; i++)
        {
            engine.OnTouch(x, y, 1);
            StepEngine(engine, 7);
        }
        Assert.NotEmpty(calls);
    }

    [Fact]
    public void A_tap_on_something_already_there_pops_and_a_tap_on_nothing_does_not()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var pops = new List<double>();
        engine.Popped += pops.Add;

        // A creature from a tap at y = 0.25 lands at about y = 0.25 (see SpawnThing), right under the next tap.
        engine.OnTouch(0.5, 0.25, 1);
        Assert.Empty(pops);   // nothing was there before

        StepEngine(engine, 1);
        engine.OnTouch(0.5, 0.25, 1);
        Assert.Equal([0.5], pops);

        StepEngine(engine, 1);
        engine.OnTouch(0.5, 0.25, 3);   // three fingers make a burst, not a pop
        Assert.Single(pops);
    }

    [Fact]
    public void A_whole_hand_on_the_screen_makes_what_its_spot_makes()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        foreach (var (x, y) in new[] { (0.1, 0.1), (0.9, 0.1), (0.5, 0.5), (0.1, 0.9), (0.9, 0.9), (0.4, 0.3) })
        {
            engine.OnTouch(x, y, 5);
            StepEngine(engine, 2);
        }
        var made = engine.World.Live.Select(e => e.Recipe?.Name).OfType<string>()
            .Where(n => n != BuiltInRecipes.Burst.Name && n != BuiltInRecipes.Sparkle.Name).Distinct().ToList();
        Assert.True(made.Count > 1, $"every hand made the same thing: {string.Join(", ", made)}");
    }

    [Fact]
    public void A_mash_drops_a_waiting_noise()

    {
        var (engine, calls) = CallingEngine(ToySettings.Default, roll: 0);
        var (x, y) = TouchFor(AnimalCalls.HasCall);
        engine.OnTouch(x, y, 1);
        engine.OnTouch(0.5, 0.5, 4);
        StepEngine(engine, 4);
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData(5, TimeOfDay.Dawn)]
    [InlineData(9, TimeOfDay.Morning)]
    [InlineData(12, TimeOfDay.Midday)]
    [InlineData(15, TimeOfDay.Afternoon)]
    [InlineData(19, TimeOfDay.Evening)]
    public void A_session_starts_with_the_sky_the_clock_shows_and_keeps_the_place(int hour, TimeOfDay expected)
    {
        var world = new World();
        var vik = new Scene(Landscape.Beach, TimeOfDay.Evening, Weather.Rain, "Reynisfjara, Iceland", "A black sand beach.");
        world.Load(0, [], [], scene: vik);
        var now = new DateTime(2026, 10, 26, hour, 30, 0);
        _ = new ToyEngine(world, new Mixer(), new SpeechLibrary(new ClipStore(_dir), null), ToySettings.Default, new Random(1), clock: () => now);

        Assert.Equal(vik with { TimeOfDay = expected }, world.Scene);
    }

    [Fact]
    public void The_time_of_day_fades_in_rather_than_jumping()
    {
        var world = new World();
        var hour = 9;
        var engine = new ToyEngine(world, new Mixer(), new SpeechLibrary(new ClipStore(_dir), null), ToySettings.Default, new Random(1),
            clock: () => new DateTime(2026, 10, 26, hour, 0, 0));
        Assert.Equal(TimeOfDay.Morning, world.Scene.TimeOfDay);

        world.Tick(30);
        hour = 18;
        engine.StartSession();
        Assert.Equal(TimeOfDay.Evening, world.Scene.TimeOfDay);
        Assert.Equal(TimeOfDay.Morning, world.PreviousScene?.TimeOfDay);
        Assert.Equal(world.Time, world.SceneChangedAt);
    }

    [Fact]
    public void Without_a_clock_the_scene_keeps_its_time()
    {
        var world = new World();
        var evening = Scene.Default with { TimeOfDay = TimeOfDay.Evening };
        world.Load(0, [], [], scene: evening);
        _ = new ToyEngine(world, new Mixer(), new SpeechLibrary(new ClipStore(_dir), null), ToySettings.Default, new Random(1));
        Assert.Equal(evening, world.Scene);
    }

    private static IEnumerable<Entity> Things(ToyEngine engine) => engine.World.Live.Where(e => e.Role == EntityRole.Thing);

    [Theory]
    [InlineData(0.05, 0.1)]    // the puffbird's spot
    [InlineData(0.4, 0.6)]     // an animal's
    [InlineData(0.9, 0.82)]    // an animal's, low on the grass
    public void A_creature_made_by_a_tap_comes_up_under_the_finger(double x, double y)
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        engine.OnTouch(x, y, 1);
        var made = Assert.Single(Things(engine));
        Assert.Equal(RecipeKind.Creature, made.Recipe!.Kind);
        Assert.InRange(made.Y, y - 0.02, y + 0.02);
        Assert.InRange(made.X, x - 0.02, x + 0.02);
    }

    [Fact]
    public void A_plant_made_by_a_tap_grows_with_its_head_near_the_finger()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var plant = BuiltInRecipes.Palette.Select((r, i) => (r, i)).First(p => p.r.Kind == RecipeKind.Plant && p.i < ToyEngine.TouchColumns * ToyEngine.TouchRows);
        var (column, row) = (plant.i % ToyEngine.TouchColumns, plant.i / ToyEngine.TouchColumns);
        var x = (column + 0.5) / ToyEngine.TouchColumns;
        // A tap low in its spot, on the ground: the plant's head comes up where the finger is.
        var y = Math.Max(0.66, (row + 0.9) / ToyEngine.TouchRows);
        if ((int)(y * ToyEngine.TouchRows) != row) y = (row + 0.9) / ToyEngine.TouchRows;
        engine.OnTouch(x, y, 1);
        var made = Assert.Single(Things(engine));
        var r = ThingSize.BodyRadius(made, engine.World.Style);
        Assert.True(Math.Abs(made.Y - (1.3 * r) - y) < 0.1 || made.Y <= 0.75, $"plant at {made.Y:0.00} for a tap at {y:0.00}");
        Assert.Same(made, engine.World.Touch(x, made.Y - (ThingSize.StemRadii * r), 16.0 / 9));
    }

    [Fact]
    public void Touch_reaches_every_family_of_the_palette()
    {
        var engine = new ToyEngine(new World(), new Mixer(), new SpeechLibrary(new ClipStore(_dir), null),
            ToySettings.Default with { Calm = CalmLevel.BigToddler }, new Random(5));
        // Taps come faster than the calm level makes things, so count the families the taps chose.
        for (var round = 0; round < 2; round++)
            for (var row = 0; row < ToyEngine.TouchRows; row++)
                for (var column = 0; column < ToyEngine.TouchColumns; column++)
                {
                    engine.World.Clear();
                    engine.OnTouch((column + 0.5) / ToyEngine.TouchColumns, (row + 0.5) / ToyEngine.TouchRows, 1);
                }
        var never = Enumerable.Range(0, engine.World.Families.Count).Where(slot => engine.World.Families.Uses(slot) == 0);
        Assert.Empty(never.Select(slot => BuiltInRecipes.Palette[slot].Name));
    }

    [Fact]
    public void A_slap_of_five_fingers_makes_one_thing_and_one_burst()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        for (var id = 1; id <= 5; id++) engine.OnFingerDown(id, 0.4 + (id * 0.02), 0.4, 16.0 / 9);
        Assert.Single(Things(engine));
        Assert.Single(engine.World.Live, e => e.Recipe == BuiltInRecipes.Burst);
    }

    [Fact]
    public void A_hand_resting_on_the_screen_does_not_turn_later_taps_into_slaps()
    {
        var (engine, _) = CallingEngine(ToySettings.Default with { Calm = CalmLevel.BigToddler });
        engine.OnFingerDown(1, 0.05, 0.9, 16.0 / 9);
        engine.OnFingerDown(2, 0.08, 0.92, 16.0 / 9);
        StepEngine(engine, 2);
        engine.OnFingerDown(3, 0.6, 0.3, 16.0 / 9);
        StepEngine(engine, 2);
        engine.OnFingerDown(4, 0.8, 0.5, 16.0 / 9);
        Assert.DoesNotContain(engine.World.Live, e => e.Recipe == BuiltInRecipes.Burst);
        Assert.Equal(3, Things(engine).Count());
    }

    [Fact]
    public void A_stroke_leaves_a_trail_of_sparkles()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        engine.OnFingerDown(1, 0.1, 0.3, 16.0 / 9);
        for (var x = 0.1; x <= 0.9; x += 0.01) engine.OnFingerMove(1, x, 0.3, 16.0 / 9);
        Assert.True(engine.World.Live.Count(e => e.Recipe == BuiltInRecipes.Sparkle) >= 10);
        Assert.Single(Things(engine));
    }

    [Fact]
    public void A_tap_on_a_starter_animal_says_its_name_but_not_every_time()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var cow = engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = BuiltInRecipes.Animals.Cow, X = 0.5, Y = 0.4, Born = 0 });
        engine.OnTouch(0.5, 0.4, 1);
        Assert.Contains(engine.World.Live, e => e.Role == EntityRole.Word && e.Text == "kýr");
        Assert.Single(Things(engine));   // tapping a thing acts on it; it makes nothing new
        StepEngine(engine, 1);
        engine.OnTouch(0.5, 0.4, 1);
        Assert.Single(engine.World.Live, e => e.Role == EntityRole.Word);
        StepEngine(engine, ToyEngine.TapNameGap);
        engine.OnTouch(cow.X, cow.Y, 1);
        Assert.Contains(engine.World.Live, e => e.Role == EntityRole.Word && e.Text == "kýr" && e.Born > 4);
    }

    [Fact]
    public void Tapping_from_one_thing_to_another_of_its_kind_counts_them()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        foreach (var x in new[] { 0.2, 0.5, 0.8 })
            engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = BuiltInRecipes.Animals.Sheep, X = x, Y = 0.4, Born = 0 });
        engine.OnTouch(0.2, 0.4, 1);
        StepEngine(engine, 1);
        engine.OnTouch(0.5, 0.4, 1);
        Assert.Contains(engine.World.Live, e => e.Role == EntityRole.Letter && e.Text == "2");
        StepEngine(engine, 1);
        engine.OnTouch(0.8, 0.4, 1);
        Assert.Contains(engine.World.Live, e => e.Role == EntityRole.Letter && e.Text == "3");
    }

    [Fact]
    public void Tapping_one_thing_long_enough_grows_it_where_it_stands_and_never_back()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var tadpole = engine.World.Families[slot] with { Name = "tadpole", GrowsInto = "frog" };
        var frog = engine.World.Families[slot] with { Name = "frog", GrowsInto = "tadpole" };
        Assert.True(engine.World.Families.Restyle(slot, frog, 1));
        var thing = engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = tadpole, X = 0.5, Y = 0.4, Born = 0 });
        var grew = new List<string>();
        engine.Grew += (was, now) => grew.Add($"{was.Name}>{now.Name}");
        for (var tap = 1; tap < ToyEngine.TapsToGrow; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
            Assert.Same(thing, Assert.Single(Things(engine)));
        }
        engine.OnTouch(0.5, 0.4, 1);
        var grown = Assert.Single(Things(engine));
        Assert.Same(frog, grown.Recipe);
        Assert.Equal((0.5, 0.4), (grown.X, grown.Y));
        Assert.Contains(engine.World.Live, e => e.Recipe == BuiltInRecipes.Sparkle);
        Assert.Equal(["tadpole>frog"], grew);

        // The frog says it grows into a tadpole; the thing was a tadpole, so it stays a frog.
        for (var tap = 0; tap < ToyEngine.TapsToGrow * 2; tap++)
        {
            StepEngine(engine, 1);
            engine.OnTouch(0.5, 0.4, 1);
        }
        // It is grown up now, so staying with it brings young ones beside it, and it stays a frog.
        Assert.All(Things(engine), t => Assert.Same(frog, t.Recipe));
        Assert.Equal(1 + ToyEngine.MostYoung, Things(engine).Count());
        Assert.Single(grew);
    }

    [Fact]
    public void A_young_thing_in_the_growth_book_grows_without_the_model_saying_so()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var acorn = engine.World.Families[slot] with { Name = "acorn", GrowsInto = null };
        var oak = engine.World.Families[slot] with { Name = "oak tree", GrowsInto = null };
        Assert.True(engine.World.Families.Restyle(slot, oak, 1));
        engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = acorn, X = 0.5, Y = 0.4, Born = 0 });
        for (var tap = 1; tap <= ToyEngine.TapsToGrow; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
        }
        Assert.Same(oak, Assert.Single(Things(engine)).Recipe);
    }

    [Fact]
    public void A_thing_with_no_known_next_stage_asks_at_the_third_tap_and_grows_once_it_is_learned()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var nymph = engine.World.Families[slot] with { Name = "mayfly nymph", GrowsInto = null };
        var mayfly = nymph with { Name = "mayfly" };
        Assert.True(engine.World.Families.Restyle(slot, nymph, 1));
        engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = nymph, X = 0.5, Y = 0.4, Born = 0 });
        var wanted = new List<int>();
        engine.GrowthWanted += wanted.Add;
        for (var tap = 1; tap <= ToyEngine.AskGrowthAtTap; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
        }
        Assert.Equal([slot], wanted);

        // The director learns it and brings the grown form; the next row of taps grows the nymph.
        engine.LearnGrowth("mayfly nymph", "mayfly");
        Assert.True(engine.World.Families.Restyle(slot, mayfly, 2));
        StepEngine(engine, ToyEngine.GrowRowSeconds + 1);
        for (var tap = 1; tap <= ToyEngine.TapsToGrow; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
        }
        Assert.Same(mayfly, Assert.Single(Things(engine)).Recipe);
    }

    [Fact]
    public void A_grown_up_thing_tapped_long_enough_gets_a_small_young_one_beside_it_and_at_most_two()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var bear = engine.World.Families[slot] with { Name = "brown bear", GrowsInto = null };
        Assert.True(engine.World.Families.Restyle(slot, bear, 1));
        var parent = engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = bear, X = 0.5, Y = 0.4, Born = 0, Scale = 1 });
        var appeared = 0;
        engine.YoungAppeared += _ => appeared++;
        for (var tap = 1; tap < ToyEngine.TapsToGrow; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
        }
        Assert.Single(Things(engine));
        engine.OnTouch(0.5, 0.4, 1);
        var young = Assert.Single(Things(engine), t => t != parent);
        Assert.Same(bear, young.Recipe);
        Assert.Equal(ToyEngine.YoungScale, young.Scale, 3);
        Assert.NotEqual(parent.X, young.X);

        for (var tap = 0; tap < ToyEngine.TapsToGrow * 4; tap++)
        {
            StepEngine(engine, 1);
            engine.OnTouch(0.5, 0.4, 1);
        }
        Assert.Equal(1 + ToyEngine.MostYoung, Things(engine).Count());
        Assert.Equal(ToyEngine.MostYoung, appeared);

        // A young one has none of its own.
        for (var tap = 0; tap < ToyEngine.TapsToGrow * 2; tap++)
        {
            StepEngine(engine, 1);
            engine.OnTouch(young.X, young.Y, 1);
        }
        Assert.Equal(1 + ToyEngine.MostYoung, Things(engine).Count());
    }

    [Fact]
    public void Taps_far_apart_do_not_grow_a_thing()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var acorn = engine.World.Families[slot] with { Name = "acorn", GrowsInto = "oak tree" };
        Assert.True(engine.World.Families.Restyle(slot, engine.World.Families[slot] with { Name = "oak tree" }, 1));
        engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = acorn, X = 0.5, Y = 0.4, Born = 0 });
        for (var tap = 0; tap < ToyEngine.TapsToGrow * 2; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, ToyEngine.GrowRowSeconds + 0.5);
        }
        Assert.Same(acorn, Assert.Single(Things(engine)).Recipe);
    }

    [Fact]
    public void A_thing_whose_grown_form_is_not_known_asks_for_it_and_grows_when_it_comes()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        var slot = Enumerable.Range(0, engine.World.Families.Count).First(KeyFamilies.CanRestyle);
        var tadpole = engine.World.Families[slot] with { Name = "tadpole", GrowsInto = "frog" };
        Assert.True(engine.World.Families.Restyle(slot, tadpole, 1));
        engine.World.Add(new Entity { Id = engine.World.NextId(), Role = EntityRole.Thing, Recipe = tadpole, X = 0.5, Y = 0.4, Born = 0 });
        var wanted = new List<int>();
        engine.GrowthWanted += wanted.Add;
        for (var tap = 1; tap <= ToyEngine.TapsToGrow; tap++)
        {
            engine.OnTouch(0.5, 0.4, 1);
            StepEngine(engine, 1);
            if (tap < ToyEngine.AskGrowthAtTap) Assert.Empty(wanted);
        }
        Assert.Equal([slot, slot], wanted);
        Assert.Same(tadpole, Assert.Single(Things(engine)).Recipe);

        // The director brings the frog: the tapped tadpole becomes it, rather than a second thing appearing.
        var frog = tadpole with { Name = "frog", GrowsInto = null };
        Assert.True(engine.World.Families.Restyle(slot, frog, 2));
        engine.Show(frog);
        var grown = Assert.Single(Things(engine));
        Assert.Same(frog, grown.Recipe);
        Assert.Equal((0.5, 0.4), (grown.X, grown.Y));
    }

    [Fact]
    public void The_touch_exit_works_again_after_the_page_changes_with_a_finger_still_counted_as_down()
    {
        var (engine, _) = CallingEngine(ToySettings.Default);
        engine.OnFingerDown(1, 0.02, 0.02, 16.0 / 9);
        engine.OnFingerDown(2, 0.98, 0.98, 16.0 / 9);
        // The lifts never come (they went to a page that is gone); the mode changes.
        engine.ResetInput();
        engine.OnFingerDown(3, 0.02, 0.02, 16.0 / 9);
        engine.OnFingerDown(4, 0.98, 0.98, 16.0 / 9);
        StepEngine(engine, TouchGate.HoldSeconds + 0.2);
        Assert.NotNull(engine.TouchGate.Challenge);
    }

    /// <summary>An engine whose noise dice always roll <paramref name="roll"/> (0 always calls), and the shapes it called.</summary>
    private (ToyEngine Engine, List<Shape> Calls) CallingEngine(ToySettings settings, double? roll = null)
    {
        var engine = new ToyEngine(new World(), new Mixer(), new SpeechLibrary(new ClipStore(_dir), null),
            settings with { LanguageWeights = new() { ["is"] = 1 } }, new Random(3), roll is { } r ? new FixedRandom(r) : new Random(11));
        var calls = new List<Shape>();
        engine.AnimalCalled += calls.Add;
        return (engine, calls);
    }

    private static Recipe RecipeAt(double x, double y) =>
        BuiltInRecipes.Palette[((int)(x * 6) + (6 * (int)(y * 4))) % BuiltInRecipes.Palette.Count];

    private static void WriteTone(string path, int rate, double seconds)
    {
        var samples = new float[(int)(rate * seconds)];
        for (var i = 0; i < samples.Length; i++) samples[i] = 0.3f * MathF.Sin(2 * MathF.PI * 440 * i / rate);
        using var file = File.Create(path);
        WavFile.Write(file, samples, rate);
    }

    /// <summary>A screen spot whose tap makes an animal matching <paramref name="wanted"/>; see <see cref="ToyEngine.OnTouch"/>.</summary>
    private static (double X, double Y) TouchFor(Func<Shape, bool> wanted)
    {
        for (var row = 0; row < 4; row++)
            for (var column = 0; column < 6; column++)
            {
                var recipe = BuiltInRecipes.Palette[(column + (6 * row)) % BuiltInRecipes.Palette.Count];
                if (wanted(recipe.Body.Shape)) return ((column + 0.5) / 6, (row + 0.5) / 4);
            }
        throw new InvalidOperationException("no tap spot makes that kind of animal");
    }

    private static void StepEngine(ToyEngine engine, double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.05) engine.Update(0.05);
    }

    private sealed class FixedRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }

    private void Press(int scan, string ch)
    {
        _engine.OnKey(new KeyPress(_clock, scan, ch, false, true));
        _clock = _clock.AddMilliseconds(80);
        _engine.OnKey(new KeyPress(_clock, scan, ch, false, false));
        _clock = _clock.AddMilliseconds(80);
    }

    private void Type(string text)
    {
        foreach (var c in text) Press(0x1E + (c % 9), c.ToString());
    }

    /// <summary>A press every two seconds for this long.</summary>
    private void PlayFor(double seconds)
    {
        for (var t = 0.0; t < seconds; t += 2)
        {
            Press(0x25, "k");
            Step(Math.Min(2, seconds - t));
        }
    }

    private void Step(double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.05) _engine.Update(0.05);
        _clock = _clock.AddSeconds(seconds);
    }

    /// <summary>A voice that takes as long as the test wants to make its first word.</summary>
    private sealed class SlowVoice : ISpeech
    {
        public ManualResetEventSlim Ready { get; } = new();

        public Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default) =>
            Task.Run(() =>
            {
                Ready.Wait(cancellationToken);
                using var s = new MemoryStream();
                WavFile.Write(s, new float[4800], Mixer.SampleRate);
                return (byte[]?)s.ToArray();
            }, cancellationToken);
    }

    private sealed class SilentVoice : ISpeech
    {
        public Task<byte[]?> SpeakAsync(string languageTag, string text, CancellationToken cancellationToken = default) =>
            Task.FromResult<byte[]?>(null);
    }
}
