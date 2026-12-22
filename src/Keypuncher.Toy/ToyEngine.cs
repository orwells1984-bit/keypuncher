using Keypuncher.Audio;
using Keypuncher.Core;
using Keypuncher.Language;
using Keypuncher.Storage;

namespace Keypuncher.Toy;

/// <summary>
/// The reflex loop. Every key or tap gets an answer in the same frame: a thing from the key's family,
/// a note whose pitch follows the key's column, and for letters and digits the glyph and its sound.
/// How much appears, and for how long play lasts, comes from the calm level in <see cref="Settings"/>.
/// No model runs here. Call everything from one thread (the UI thread); the mixer is the only thing
/// shared with another thread, and it is built for that.
/// </summary>
public sealed class ToyEngine
{
    /// <summary>Pitches run up a pentatonic scale from G3 at the left of the keyboard.</summary>
    private const int LowestKeyMidi = 55;
    /// <summary>A letter's word waits this long. A later letter with a word of its own takes its place, and a mash
    /// or a digit drops it; other keys and taps leave it be, so a child who keeps pressing still hears words.</summary>
    private const double WordDelay = 0.9;
    /// <summary>A word whose voice is still being made when it is due keeps trying this long, then stays silent.</summary>
    private const double WordVoiceWait = 1.5;
    private const double CountInterval = 0.55;
    /// <summary>A press past the calm level's rate wakes a thing this close to its key's place (0..1 of the screen);
    /// about two keys' width, so the answer stays where the child pressed.</summary>
    private const double WakeRadius = 0.14;
    /// <summary>How far a word's label sits from its picture, and the lowest the label may go.</summary>
    private const double WordLabelGap = 0.27, MaxWordLabelY = 0.88;
    /// <summary>Letters no word begins with; these borrow a word that contains them (Ð: fiðrildi).
    /// Any other letter without a word just says its sound.</summary>
    private static readonly HashSet<char> NeverStartsAWord = ['Ð', 'Ъ', 'Ь'];
    /// <summary>Mash bursts are at least this far apart, well under the three-flashes-a-second limit.</summary>
    private const double MinBurstGap = 0.7;
    private const double MaxBurstScale = 1.6;
    /// <summary>With no input for this long the scene settles faster, and the time stops counting as play.</summary>
    public const double QuietAfter = 20;
    /// <summary>Buzzes are at least this far apart, so a child mashing the screen feels a few soft taps a second, not a
    /// rattle.</summary>
    public const double BuzzGap = 0.25;
    /// <summary>How strong a buzz is, 0 to 1: a tap on a thing or a quick repeat, a new thing, a whole hand.</summary>
    public const double BuzzLight = 0.25, BuzzMedium = 0.45, BuzzStrong = 0.7;
    /// <summary>With no press or tap for this long nobody is playing, and the director stops asking the model for
    /// changes until someone does. On the phone (2026-12-20) it kept asking with the screen asleep, about 600 calls.</summary>
    public const double NobodyPlayingAfter = 120;
    /// <summary>The goodnight dims the sky and puts things to sleep over this many seconds.</summary>
    public const double GoodnightSeconds = 8;
    /// <summary>Once play time is up, the goodnight waits for a pause this long, so a busy child is not cut off.</summary>
    public const double PauseBeforeGoodnight = 6;
    /// <summary>The longest the goodnight waits for that pause.</summary>
    public const double MaxWindDown = 180;
    /// <summary>An animal that appears makes its noise about one time in three, so it stays a surprise. The gap
    /// between noises comes from the calm level.</summary>
    public const double CallChance = 1 / 3.0;
    /// <summary>The animal a word brings is likelier to call, right after its name: "kýr", then moo.</summary>
    public const double WordCallChance = 0.5;
    /// <summary>A noise starts this long after its animal appears, once the press's note has sounded.</summary>
    private const double CallDelay = 0.35;
    /// <summary>A noise never talks over speech: it waits this long for speech to end, then is dropped.</summary>
    private const double CallWait = 2.5;
    /// <summary>The pop a tap makes on something already there: a short sine that falls fast, like a bubble.</summary>
    private static readonly Voice PopVoice = new(Waveform.Sine, 0.002, 0.18, "pentatonic", "D3");
    /// <summary>Where the pop lands, in Hz, from the left of the screen to the right.</summary>
    private const double PopLow = 140, PopHigh = 200;
    private const double PopSweepSeconds = 0.12;
    /// <summary>The screen is cut into a grid of spots, each with its own families, as the keys are on a keyboard.</summary>
    public const int TouchColumns = 6, TouchRows = 4;
    /// <summary>The lowest a creature made under a finger goes (0..1 down the screen), so it stays on the screen.</summary>
    private const double LowestCreatureAtFinger = 0.85;
    /// <summary>Things made by keys stay above the hills' top edge; plants grow between these heights.</summary>
    private const double LowestCreature = 0.7, HighestPlant = 0.74, LowestPlant = 0.96;
    /// <summary>A tapped thing says its name at most this often, so a child tapping one thing over and over hears it
    /// now and then rather than all the time.</summary>
    public const double TapNameGap = 4;
    /// <summary>Taps on other things of the same kind this soon after the last count on: "kýr", "tveir", "þrír".</summary>
    public const double TapCountSeconds = 4;
    /// <summary>Taps in a row on one thing before it takes one step along its own growth (seed to sprout, tadpole to
    /// frog). The first taps all get the same answer, the pop and its name, because a child taps again to see that the
    /// same thing happens; only staying with it this long moves it on, so tapping never becomes a slot machine.</summary>
    public const int TapsToGrow = 5;
    /// <summary>A tap on the same thing more than this long after the last starts its row again.</summary>
    public const double GrowRowSeconds = 5;
    /// <summary>At this tap of a row, if nobody knows yet what the thing grows into, the director is asked for it,
    /// so the grown form may be ready by <see cref="TapsToGrow"/>.</summary>
    public const int AskGrowthAtTap = 3;
    /// <summary>A thing tapped <see cref="TapsToGrow"/> times before its grown form was ready grows when the director
    /// brings it, if that is no later than this after the last tap; else the grown form appears as a new thing.</summary>
    public const double GrowWaitSeconds = 60;
    /// <summary>The fingers of one hand that make a slap: from this one on, a hand gets a burst as well.</summary>
    public const int SlapFingers = 3;
    /// <summary>A trail point: a small sparkle that fades, and no sound; the finger's first touch already sounded.</summary>
    private const double TrailScale = 0.4, TrailSeconds = 1.2;

    private readonly World _world;
    private readonly Mixer _mixer;
    private readonly SpeechLibrary _speech;
    private readonly Random _random;
    private readonly Random _callRandom;
    private readonly Func<DateTime>? _clock;
    private readonly MashGrouper _mash = new();
    private readonly TouchGrouper _touches = new();
    /// <summary>Taps so far on each spot of the touch grid; a spot with more than one family takes them in turn.</summary>
    private readonly int[] _spotTaps = new int[TouchColumns * TouchRows];
    /// <summary>The kind of thing last tapped, the things of it tapped so far, and when, for counting them aloud.</summary>
    private (string Slug, HashSet<long> Things, double At)? _tapCount;
    /// <summary>When each kind of thing (by slug) last said its name for a tap.</summary>
    private readonly Dictionary<string, double> _tapNamedAt = [];
    /// <summary>The thing tapped last, how many taps in a row it has had, and when the last came.</summary>
    private (long Id, int Taps, double At)? _growRow;
    /// <summary>A thing tapped long enough to grow whose grown form the director is still choosing, by slug.</summary>
    private (long Id, string Into, double At)? _waitingToGrow;
    /// <summary>What each thing that grew this run was before (slugs), so nothing grows back into what it was.</summary>
    private readonly Dictionary<long, List<string>> _grewFrom = [];
    /// <summary>Next stages the director learned this run (by slug of the young thing), as <see cref="LearnGrowth"/> gives them.</summary>
    private readonly Dictionary<string, string> _learnedGrowth = [];
    /// <summary>The young ones that appeared beside each grown-up thing tapped long enough (by the parent's id), and
    /// the ids of those young ones, which have none of their own.</summary>
    private readonly Dictionary<long, int> _youngOf = [];
    private readonly HashSet<long> _young = [];
    /// <summary>The things the director chose this run, by slug, so a grown form stays known after its family moves on.</summary>
    private readonly Dictionary<string, Recipe> _chosen = [];
    private readonly DeadKeyComposer _composer = new();
    private readonly List<(double At, Action Do)> _scheduled = [];
    private (double At, Action Do)? _pendingWord;
    private (ClipId Clip, string Text, double X, double Until)? _unsaidWord;
    private (Shape Shape, string Slug, double X, double At, double Until)? _pendingCall;
    private double _lastCall = double.NegativeInfinity;
    private ToySettings _settings;
    private LanguageMix _mix;
    private SpawnLimiter _limiter;
    private double _lastBurst = double.NegativeInfinity;
    /// <summary>Seconds of play this session: time within <see cref="QuietAfter"/> of a press or tap. A toy left
    /// running on its own does not use up the child's play time.</summary>
    private double _played;
    private double _lastInput;
    private double _lastBuzz = double.NegativeInfinity;
    private double? _windDownSince, _asleepSince;
    private static readonly IReadOnlyDictionary<string, string> NoWords = new Dictionary<string, string>();
    /// <summary>The things (by slug) whose word the grown-ups wrote has been shown and said this session; each is
    /// named once a session, the first time it appears, so a key pressed over and over does not keep saying it.</summary>
    private readonly HashSet<string> _named = [];

    /// <param name="callRandom">Decides when animals make their noise; kept apart from <paramref name="random"/> so
    /// noises never change what appears.</param>
    /// <param name="clock">The wall clock; when given, each session starts at its time of day (<see cref="Scene.ForHour"/>).
    /// Left out, the scene keeps its time, as tests and the preview tool want.</param>
    public ToyEngine(World world, Mixer mixer, SpeechLibrary speech, ToySettings settings, Random? random = null, Random? callRandom = null,
        Func<DateTime>? clock = null)
    {
        _clock = clock;
        _world = world;
        _mixer = mixer;
        _speech = speech;
        _random = random ?? new Random();
        _callRandom = callRandom ?? new Random();
        Gate = new GrownUpGate(_random);
        TouchGate = new TouchGate(_random);
        _settings = settings;
        _mix = new LanguageMix(settings.LanguageWeights);
        _mixer.Volume = settings.Volume;
        _limiter = LimiterFor(settings.Limits);
        _world.Limits = settings.Limits;
        _world.Style = settings.Style;
        _ = AnimalCalls.Warm(settings.Limits.GentleCalls);
        StartSession();
    }

    public World World => _world;
    /// <summary>Real calls for particular animals, by slug; an animal with one makes it instead of the call its drawing
    /// borrows. Null, as in tests and the preview tool, leaves only the made-up calls.</summary>
    public ThingCalls? ThingCalls { get; set; }
    /// <summary>The screen's width over its height; set by the page from its size. Touches and spacing use it to measure
    /// in short sides, so a thing is the same size to a finger on a phone and on a wide monitor.</summary>
    public double Aspect { get; set; } = 16.0 / 9.0;
    public GrownUpGate Gate { get; }
    /// <summary>The grown-up exit for a touch screen; fed by <see cref="OnFingerDown"/> and its siblings.</summary>
    public TouchGate TouchGate { get; }
    /// <summary>Raised with a strength from 0 to 1 when a touch should be felt: a phone gives a short, soft buzz. At most
    /// one every <see cref="BuzzGap"/> seconds, never while asleep, and never when <see cref="ToySettings.Vibrate"/> is off.</summary>
    public event Action<double>? Buzzed;

    /// <summary>True once the session timer has run out; presses only make soft notes until a new session.</summary>
    public bool IsAsleep => _asleepSince is not null;
    /// <summary>True once play time is up but the child has not paused yet; things settle faster meanwhile.</summary>
    public bool IsWindingDown => _windDownSince is not null && !IsAsleep;
    /// <summary>True after <see cref="NobodyPlayingAfter"/> seconds with no press or tap; the next one makes it false.</summary>
    public bool NobodyPlaying => _world.Time - _lastInput >= NobodyPlayingAfter;
    /// <summary>Every letter, number and word in a session uses this one language, so a key keeps one sound.
    /// It is drawn from the language weights when the session starts.</summary>
    public string SessionLanguage { get; private set; } = KeyMeanings.Icelandic;

    /// <summary>The words the grown-ups wrote for things in a language (the thing's slug to its word); none by
    /// default. Asked on every press that makes a thing, so it must answer from memory. A word for one of the
    /// starter things takes the place of the toy's own; a word for any other thing is shown and said when the
    /// thing first appears in a session and can follow its first letter, while <see cref="ToySettings.SayThingWords"/> is on.</summary>
    public Func<string, IReadOnlyDictionary<string, string>> ThingWords { get; set; } = _ => NoWords;

    /// <summary>Raised when the grown-up challenge is answered.</summary>
    public event Action? GrownUpRequested;

    /// <summary>Raised when an animal makes its noise.</summary>
    public event Action<Shape>? AnimalCalled;

    /// <summary>Raised with the tap's x when a tap lands on something already there and it pops.</summary>
    public event Action<double>? Popped;

    /// <summary>Raised when one of a director-restyled family's things is put on screen, by a key or tap or by
    /// <see cref="Show"/>: the slot and the recipe. For the log, so a run shows what the child saw of the model's
    /// choices.</summary>
    public event Action<int, Recipe>? RestyledShown;

    /// <summary>Raised with a key family's slot when a child keeps tapping one of its things and what it grows into
    /// is not known yet: the director should ask for that growth next.</summary>
    public event Action<int>? GrowthWanted;

    /// <summary>A young one appeared beside a grown-up thing the child kept tapping (<see cref="YoungBeside"/>).</summary>
    public event Action<Recipe>? YoungAppeared;

    /// <summary>Raised when a tapped thing has grown in place: what it was and what it is now. For the log.</summary>
    public event Action<Recipe, Recipe>? Grew;

    public ToySettings Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            _mix = new LanguageMix(value.LanguageWeights);
            _mixer.Volume = value.Volume;
            _limiter = LimiterFor(value.Limits);
            _world.Limits = value.Limits;
            _world.Style = value.Style;
            _ = AnimalCalls.Warm(value.Limits.GentleCalls);
            if (value.LanguageWeights.GetValueOrDefault(SessionLanguage) <= 0)
            {
                SessionLanguage = _mix.Pick(_random);
                // Things were named in the language that has just gone; in the new one they have not been.
                _named.Clear();
            }
        }
    }

    /// <summary>Starts the session timer again, picks the session's language and wakes the scene from a
    /// goodnight, and with a clock sets the sky to the hour; call when play starts.</summary>
    public void StartSession()
    {
        _played = 0;
        _lastInput = _world.Time;
        SessionLanguage = _mix.Pick(_random);
        _windDownSince = _asleepSince = null;
        _named.Clear();
        _world.Night = 0;
        _world.Quiet = false;
        // The sky agrees with the window when play starts; the director moves it on from there. SetScene fades it,
        // so a new session never jumps, and SceneGround keeps the calm level's brightness whatever the hour.
        if (_clock is { } clock) _world.SetScene(_world.Scene with { TimeOfDay = Scene.ForHour(clock().Hour) });
    }

    public void OnKey(KeyPress press)
    {
        if (Gate.Feed(press, _world.Time))
        {
            GrownUpRequested?.Invoke();
            return;
        }
        if (!press.IsDown)
        {
            _mash.Feed(press);
            return;
        }
        WakeAfterRest();
        _lastInput = _world.Time;
        if (IsAsleep)
        {
            if (_mash.Feed(press).Kind is PressKind.Single or PressKind.Mash) SleepyNote(KeyboardGeometry.Position(press.ScanCode).X);
            return;
        }

        if (press.IsDeadKey)
        {
            // The accent key on its own: something visible now, the accent lands on the next vowel.
            _mash.Feed(press with { Character = null });
            _composer.FeedDeadKey(press.Character ?? "");
            var (x, y) = KeyboardGeometry.Position(press.ScanCode);
            SpawnEffect(BuiltInRecipes.Sparkle, x, y, 0.8, 1.0);
            PlayNote(BuiltInRecipes.Sparkle.Voice, Notes.Parse(BuiltInRecipes.Sparkle.Voice.Root), 0.5, x);
            return;
        }

        var character = press.Character;
        var (kind, ev) = _mash.Feed(press);
        if (kind is PressKind.Single) character = _composer.Feed(character);
        if (ev is null) return;

        switch (kind)
        {
            case PressKind.Single:
                CancelCounting();
                Respond(ev with { Character = character }, speak: true);
                break;
            case PressKind.Repeat:
                Respond(ev with { Character = null }, speak: false);
                break;
            case PressKind.Mash:
                CancelScheduled();
                Mash(ev);
                break;
        }
    }

    /// <summary>A finger landed at 0..1 coordinates on a screen this wide over high. The touch exit sees it first; then
    /// <see cref="TouchGrouper"/> says whether it starts a touch of its own or is one more finger of a hand already
    /// answered, which only adds a burst once the hand is a slap.</summary>
    public void OnFingerDown(long id, double x, double y, double aspect)
    {
        Aspect = aspect;
        (x, y) = (ClampToScreen(x), ClampToScreen(y));
        if (TouchGate.FingerDown(id, x, y, aspect, _world.Time))
        {
            GrownUpRequested?.Invoke();
            return;
        }
        var down = _touches.Down(id, x, y, aspect, _world.Time);
        if (down.Kind == TouchKind.Joined) JoinHand(x, y, down.Fingers);
        else OnTouch(x, y, 1, soft: down.Kind == TouchKind.Repeat);
    }

    /// <summary>A finger moved: the touch exit follows it, and a stroke leaves a trail of sparkles behind it.</summary>
    public void OnFingerMove(long id, double x, double y, double aspect)
    {
        (x, y) = (ClampToScreen(x), ClampToScreen(y));
        TouchGate.FingerMove(id, x, y, aspect, _world.Time);
        if (_touches.Move(id, x, y, aspect) is { } point) Trail(point.X, point.Y);
    }

    public void OnFingerUp(long id)
    {
        TouchGate.FingerUp(id, _world.Time);
        _touches.Up(id);
    }

    /// <summary>A touch at 0..1 coordinates: <paramref name="fingers"/> of one hand, and <paramref name="soft"/> when it
    /// came hard on the heels of the last touch. On a thing already there it acts on that thing: a pop, its name, and
    /// counting when the child goes from one to another of the same kind. On empty screen it makes its spot's thing
    /// under the finger. Three fingers or more make a burst too.</summary>
    public void OnTouch(double x, double y, int fingers, bool soft = false)
    {
        (x, y) = (ClampToScreen(x), ClampToScreen(y));
        WakeAfterRest();
        _lastInput = _world.Time;
        if (IsAsleep)
        {
            SleepyNote(x);
            return;
        }
        CancelCounting();
        var hit = _world.Touch(x, y, Aspect);
        if (fingers >= SlapFingers)
        {
            _pendingCall = null;
            // A whole hand makes what its spot makes. A touch has no key, so before this every one made the first
            // family's thing: on the phone on 2026-12-20, 80% of a child's touches were three fingers or more, and
            // half of all things made were puffbirds.
            Mash(new InputEvent(DateTimeOffset.Now, 0, null, x, y, fingers), SpotFamily(x, y));
            Buzz(BuzzStrong);
            return;
        }
        if (hit is not null)
        {
            TapThing(hit, x, soft);
            Buzz(BuzzLight);
            return;
        }
        var recipe = SpotFamily(x, y);
        var made = SpawnOrWake(recipe, x, y, soft ? 0.7 : 1, DateTimeOffset.Now, atFinger: true);
        Buzz(soft ? BuzzLight : BuzzMedium);
        PlayNote(recipe.Voice, Notes.Degree("pentatonic", LowestKeyMidi, (int)(x * 13)), soft ? 0.45 : 0.7, x);
        if (!soft) MaybeCall(recipe, x, CallChance);
        if (made is not null) ScheduleThingWord(made);
    }

    private void Buzz(double strength)
    {
        if (!_settings.Vibrate || IsAsleep || _world.Time - _lastBuzz < BuzzGap) return;
        _lastBuzz = _world.Time;
        Buzzed?.Invoke(strength);
    }

    /// <summary>One more finger of a hand already answered: it counts as play, and the finger that makes the hand a slap
    /// adds a burst and a chord, but no second thing.</summary>
    private void JoinHand(double x, double y, int fingers)
    {
        _lastInput = _world.Time;
        if (IsAsleep || fingers != SlapFingers) return;
        _pendingCall = null;
        Mash(new InputEvent(DateTimeOffset.Now, 0, null, x, y, fingers), spawn: false);
    }

    /// <summary>A point on a stroke: a small sparkle that fades, and no sound.</summary>
    private void Trail(double x, double y)
    {
        _lastInput = _world.Time;
        if (IsAsleep) return;
        SpawnEffect(BuiltInRecipes.Sparkle, x, y, TrailScale, TrailSeconds);
    }

    /// <summary>Just inside the screen, so a touch on its very edge belongs to the last spot of the grid.</summary>
    private static double ClampToScreen(double v) => Math.Clamp(v, 0, 0.9999);

    /// <summary>The family a tap on empty screen makes. The screen is a grid of <see cref="TouchColumns"/> by
    /// <see cref="TouchRows"/> spots; the palette has more families than spots, so a spot with two takes them in turn,
    /// and every family, the dinosaurs and sea animals too, can be made by touch.</summary>
    private Recipe SpotFamily(double x, double y)
    {
        const int spots = TouchColumns * TouchRows;
        var spot = Math.Min((int)(x * TouchColumns), TouchColumns - 1) + (TouchColumns * Math.Min((int)(y * TouchRows), TouchRows - 1));
        var choices = Math.Max(1, (_world.Families.Count - spot + spots - 1) / spots);
        var slot = (uint)(spot + (spots * (_spotTaps[spot]++ % choices)));
        _world.Families.Use(slot);
        return _world.Families.For(slot);
    }

    /// <summary>A tap on a thing already there: it pops, and says its name (at most every <see cref="TapNameGap"/>);
    /// going on to other things of the same kind counts them aloud, up to the calm level's count. Specific touches are
    /// what helped 24 to 30 month olds learn words in studies; touching anywhere did not.</summary>
    private void TapThing(Entity thing, double x, bool soft)
    {
        Pop(x, soft);
        if (thing.Recipe is not { } recipe) return;
        if (TapToGrow(thing, recipe)) return;
        var slug = Slugs.For(recipe.Name);
        var now = _world.Time;
        if (_tapCount is { } count && count.Slug == slug && now - count.At <= TapCountSeconds)
        {
            if (!count.Things.Contains(thing.Id))
            {
                _tapCount = count with { At = now };
                if (count.Things.Count < Math.Min(_settings.Limits.CountUpTo, 9))
                {
                    count.Things.Add(thing.Id);
                    if (KeyMeanings.For(SessionLanguage, count.Things.Count.ToString()) is { Clip: { } clip } said)
                    {
                        CancelWord();
                        _pendingCall = null;
                        ShowGlyph(said.Display, x);
                        Say(clip, said.FallbackText, x);
                    }
                }
                return;
            }
        }
        else _tapCount = (slug, [thing.Id], now);
        if (!NameOnTap(thing, recipe, slug) && !soft) MaybeCall(recipe, x, CallChance);
    }

    /// <summary>The director learned that <paramref name="name"/> grows into <paramref name="into"/> (the model named
    /// it and the checker confirmed it), so taps can grow it.</summary>
    public void LearnGrowth(string name, string into) => _learnedGrowth[Slugs.For(name)] = into;

    /// <summary>What <paramref name="recipe"/> grows into next, if anyone knows: its pick said so and the checker
    /// confirmed it, the director learned it this run, or it is in the <see cref="GrowthBook"/>.</summary>
    public string? IntoOf(Recipe recipe) =>
        recipe.GrowsInto ?? _learnedGrowth.GetValueOrDefault(Slugs.For(recipe.Name)) ?? GrowthBook.Of(recipe.Name);

    /// <summary>Counts taps in a row on one thing; the <see cref="TapsToGrow"/>th moves it one step along its own
    /// growth (<see cref="IntoOf"/>), and never back to something it was. A thing with no next stage known has the
    /// director asked for one at the <see cref="AskGrowthAtTap"/>th tap; a grown-up one gets a young one beside it at
    /// the <see cref="TapsToGrow"/>th (<see cref="YoungBeside"/>). Returns whether the tap did either.</summary>
    private bool TapToGrow(Entity thing, Recipe recipe)
    {
        var now = _world.Time;
        var taps = _growRow is { } row && row.Id == thing.Id && now - row.At <= GrowRowSeconds ? row.Taps + 1 : 1;
        _growRow = (thing.Id, taps, now);
        if (IntoOf(recipe) is not { } into || GrowsBack(thing, recipe, into))
        {
            if (taps == AskGrowthAtTap) AskForGrowth(recipe);
            if (taps < TapsToGrow) return false;
            _growRow = null;
            return YoungBeside(thing, recipe);
        }
        var grown = GrownForm(into);
        if (grown is null && taps == AskGrowthAtTap) AskForGrowth(recipe);
        if (taps < TapsToGrow) return false;
        _growRow = null;
        if (grown is not null)
        {
            Grow(thing, recipe, grown);
            return true;
        }
        AskForGrowth(recipe);
        _waitingToGrow = (thing.Id, Slugs.For(into), now);
        return false;
    }

    /// <summary>The most young ones that appear beside one grown-up thing.</summary>
    public const int MostYoung = 2;
    /// <summary>How big a young one is beside its grown-up, as a part of it.</summary>
    public const double YoungScale = 0.55;

    /// <summary>A grown-up thing tapped long enough to grow, that has no next stage, gets a young one of its kind
    /// beside it (a calf by the cow, a seedling by the oak), smaller, with a sparkle and a higher note; at most
    /// <see cref="MostYoung"/> each, and a young one has none. Most things a child meets are grown up already, so
    /// staying with one still brings something. Returns whether one appeared.</summary>
    private bool YoungBeside(Entity parent, Recipe recipe)
    {
        if (_young.Contains(parent.Id) || _youngOf.GetValueOrDefault(parent.Id) >= MostYoung || IsAsleep) return false;
        var side = _youngOf.GetValueOrDefault(parent.Id) == 0 == (parent.X < 0.5) ? 1 : -1;
        var x = Math.Clamp(parent.X + (side * 0.07), 0.03, 0.97);
        // A plant's young one stands on the same ground; an animal's at its feet.
        var y = recipe.Kind == RecipeKind.Plant ? parent.Y : Math.Min(parent.Y + 0.03, 0.97);
        // Where the toy has the young one as a thing of its own (a lamb for the sheep), that is what appears;
        // otherwise a small one of the same kind.
        var born = GrowthBook.YoungOf(recipe.Name) is { } name && GrownForm(name) is { } own ? own : recipe;
        var young = _world.Add(new Entity
        {
            Id = _world.NextId(), Role = EntityRole.Thing, Recipe = born, X = x, Y = y,
            Born = _world.Time, Scale = parent.Scale * YoungScale, Phase = _random.NextDouble(),
        });
        _youngOf[parent.Id] = _youngOf.GetValueOrDefault(parent.Id) + 1;
        _young.Add(young.Id);
        SpawnEffect(BuiltInRecipes.Sparkle, x, y, 0.6, 1.0);
        PlayNote(recipe.Voice, Notes.Parse(recipe.Voice.Root) + 12, 0.5, x);
        YoungAppeared?.Invoke(born);
        return true;
    }

    private bool GrowsBack(Entity thing, Recipe recipe, string into)
    {
        var slug = Slugs.For(into);
        return slug == Slugs.For(recipe.Name) || (_grewFrom.TryGetValue(thing.Id, out var was) && was.Contains(slug));
    }

    /// <summary>The recipe for what a thing grows into, if the toy has it: a key family's thing now, one the director
    /// chose this run, or one on the screen or in the background.</summary>
    private Recipe? GrownForm(string into)
    {
        var slug = Slugs.For(into);
        bool Is(Recipe? r) => r is not null && Slugs.For(r.Name) == slug;
        return _world.Families.All.FirstOrDefault(Is)
            ?? _chosen.GetValueOrDefault(slug)
            ?? _world.Live.Select(e => e.Recipe).FirstOrDefault(r => r is not null && Is(r))
            ?? _world.Baked.Select(e => e.Recipe).LastOrDefault(r => r is not null && Is(r));
    }

    /// <summary>Asks the director for the growth of the family that makes <paramref name="recipe"/> now; a thing whose
    /// family has moved on to something else cannot be asked for.</summary>
    private void AskForGrowth(Recipe recipe)
    {
        if (_world.Families.RestyledSlot(recipe) is { } slot) GrowthWanted?.Invoke(slot);
    }

    /// <summary>The thing becomes <paramref name="grown"/> where it stands, with a sparkle, a rising note and its new name.</summary>
    private void Grow(Entity thing, Recipe was, Recipe grown)
    {
        var next = _world.Replace(thing, new Entity
        {
            Id = _world.NextId(), Role = EntityRole.Thing, Recipe = grown, X = thing.X, Y = thing.Y,
            Born = _world.Time, Scale = thing.Scale, Phase = thing.Phase,
        });
        var before = _grewFrom.Remove(thing.Id, out var list) ? list : [];
        before.Add(Slugs.For(was.Name));
        _grewFrom[next.Id] = before;
        if (_waitingToGrow?.Id == thing.Id) _waitingToGrow = null;
        SpawnEffect(BuiltInRecipes.Sparkle, next.X, next.Y, 0.8, 1.2);
        PlayNote(grown.Voice, Notes.Parse(grown.Voice.Root) + 7, 0.55, next.X);
        if (_world.Families.RestyledSlot(grown) is { } slot) RestyledShown?.Invoke(slot, grown);
        Grew?.Invoke(was, grown);
        var slug = Slugs.For(grown.Name);
        _tapNamedAt.Remove(slug);
        _tapCount = null;
        NameOnTap(next, grown, slug);
    }

    /// <summary>Shows and says a tapped thing's name, unless it said it less than <see cref="TapNameGap"/> ago, speech
    /// is playing, or it has none: a starter thing's word (or the grown-ups' word for it), or the grown-ups' word for a
    /// real thing while <see cref="ToySettings.SayThingWords"/> is on. Returns whether it named it.</summary>
    private bool NameOnTap(Entity thing, Recipe recipe, string slug)
    {
        var language = SessionLanguage;
        if (TapWord(slug, language) is not { } word) return false;
        if (_tapNamedAt.TryGetValue(slug, out var at) && _world.Time - at < TapNameGap) return false;
        if (_mixer.SpeechPlaying || _pendingWord is not null || _unsaidWord is not null) return false;
        _tapNamedAt[slug] = _world.Time;
        _pendingCall = null;
        _named.Add(slug);
        var spot = Math.Clamp(thing.X, 0.15, 0.85);
        ShowWord(word, spot, thing.Y);
        SayWord(ClipCatalog.ThingClip(language, slug), word, spot);
        MaybeCall(recipe, spot, CallChance);
        return true;
    }

    private string? TapWord(string slug, string language)
    {
        var words = ThingWords(language);
        var byHand = words.TryGetValue(slug, out var w) && !string.IsNullOrWhiteSpace(w) ? w : null;
        if (!BuiltInRecipes.Concepts.ContainsKey(slug)) return _settings.SayThingWords ? byHand : null;
        if (byHand is not null) return byHand;
        var own = StarterConcepts.All.FirstOrDefault(c => c.Id == slug)?.WordIn(language);
        return string.IsNullOrWhiteSpace(own) ? null : own;
    }

    /// <summary>The longest step <see cref="Update"/> is given, so nothing jumps.</summary>
    public const double MaxStep = 0.1;

    /// <summary>The most a single frame may move the clock on: after a long stall (the PC asleep) play picks up
    /// where it was rather than racing through what was missed.</summary>
    public const double MaxCatchUp = 1;

    /// <summary>Moves the toy on by the real time since the last frame, in steps of at most <see cref="MaxStep"/>,
    /// so its clock keeps to real time however slowly the screen draws: the model's pace and the goodnight are in
    /// real minutes.</summary>
    public void Advance(double seconds)
    {
        for (var left = Math.Min(seconds, MaxCatchUp); left > 1e-9; left -= MaxStep) Update(Math.Min(left, MaxStep));
    }

    /// <summary>Advances the world and runs scheduled counting and words.</summary>
    public void Update(double dt)
    {
        if (_world.Time - _lastInput < QuietAfter) _played += dt;
        if (_windDownSince is null && _settings.SessionLength is { } length && _played >= length.TotalSeconds)
            _windDownSince = _world.Time;
        if (IsWindingDown && (_world.Time - _lastInput >= PauseBeforeGoodnight || _world.Time - _windDownSince >= MaxWindDown))
        {
            CancelScheduled();
            _asleepSince = _world.Time;
        }
        _world.Quiet = IsAsleep || IsWindingDown || _world.Time - _lastInput >= QuietAfter;
        _world.Night = _asleepSince is { } since ? Math.Min(1, (_world.Time - since) / GoodnightSeconds) : 0;
        _world.Tick(dt);
        TouchGate.Tick(_world.Time);
        for (var i = 0; i < _scheduled.Count;)
        {
            if (_scheduled[i].At > _world.Time) { i++; continue; }
            var action = _scheduled[i].Do;
            _scheduled.RemoveAt(i);
            action();
        }
        if (_pendingWord is { } word && word.At <= _world.Time)
        {
            _pendingWord = null;
            word.Do();
        }
        if (_pendingCall is { } call && call.At <= _world.Time)
        {
            if (_mixer.SpeechPlaying || _pendingWord is not null || _unsaidWord is not null)
            {
                if (_world.Time >= call.Until) _pendingCall = null;
            }
            else
            {
                _pendingCall = null;
                Call(call.Shape, call.Slug, call.X);
            }
        }
        if (_unsaidWord is { } unsaid)
        {
            if (_speech.TryGet(unsaid.Clip, unsaid.Text) is { } samples) _mixer.Speak(samples, (unsaid.X * 2) - 1);
            else if (_world.Time < unsaid.Until) return;
            _unsaidWord = null;
        }
    }

    /// <summary>After a goodnight, a rest as long as the play time makes the next press a new session, so a toy
    /// left running is awake again when the child comes back. Pressing on through the night keeps it asleep.</summary>
    private void WakeAfterRest()
    {
        if (IsAsleep && _settings.SessionLength is { } length && _world.Time - _lastInput >= length.TotalSeconds) StartSession();
    }

    /// <summary>Clears key state after the window loses focus (key-ups went elsewhere).</summary>
    public void ResetInput()
    {
        _mash.Reset();
        // Lifts can go to a page that is gone; a finger the toy still thinks is down would stop the touch exit opening.
        _touches.Reset();
        TouchGate.Reset();
    }

    /// <summary>Puts one of <paramref name="recipe"/> on screen, unprompted, with a little burst: for a thing the
    /// director has just chosen, so the child sees it as soon as it is chosen and not only when its key is next
    /// pressed, which on a slow day could be never. Counts as shown for the log.</summary>
    public void Show(Recipe recipe)
    {
        _chosen[Slugs.For(recipe.Name)] = recipe;
        // The child kept tapping a thing to see it grow, and this is what it grows into: it grows where it stands.
        if (_waitingToGrow is { } waiting && waiting.Into == Slugs.For(recipe.Name))
        {
            _waitingToGrow = null;
            if (_world.Time - waiting.At <= GrowWaitSeconds && !IsAsleep
                && _world.Live.FirstOrDefault(e => e.Id == waiting.Id && !e.IsRetiring) is { Recipe: { } was } tapped)
            {
                Grow(tapped, was, recipe);
                return;
            }
        }
        var thing = SpawnThing(recipe, 0.2 + (_random.NextDouble() * 0.6), 0.4, 1.2);
        SpawnEffect(BuiltInRecipes.Burst, thing.X, thing.Y, 0.5, 1.2);
        if (_world.Families.RestyledSlot(recipe) is { } slot) RestyledShown?.Invoke(slot, recipe);
        // Nobody pressed anything, so its word, if the grown-ups wrote one, comes with it and not after a pause:
        // once a session, like a key's thing, however often the director comes back to it.
        if (WordOfThing(recipe) is { } word && !_named.Contains(Slugs.For(recipe.Name)))
        {
            CancelWord();
            _pendingCall = null;
            NameThing(thing, word, SessionLanguage);
        }
    }

    /// <summary>The word the grown-ups wrote, in the session's language, for a thing that is not one of the toy's
    /// starter things; null when there is none or such words are switched off.</summary>
    private string? WordOfThing(Recipe recipe)
    {
        if (!_settings.SayThingWords) return null;
        var words = ThingWords(SessionLanguage);
        if (words.Count == 0) return null;
        var slug = Slugs.For(recipe.Name);
        return !BuiltInRecipes.Concepts.ContainsKey(slug) && words.TryGetValue(slug, out var word) && !string.IsNullOrWhiteSpace(word) ? word : null;
    }

    /// <summary>After the pause a letter's word waits, names a thing that has just appeared, if the grown-ups
    /// wrote a word for it and it was not named this session yet. Returns whether its word is now waiting, in
    /// the place a letter's word would take.</summary>
    private bool ScheduleThingWord(Entity thing)
    {
        if (thing.Recipe is not { } recipe || WordOfThing(recipe) is not { } word) return false;
        var slug = Slugs.For(recipe.Name);
        if (_named.Contains(slug)) return false;
        var language = SessionLanguage;
        _speech.TryGet(ClipCatalog.ThingClip(language, slug), word); // start loading now so it is ready when the pause comes
        _pendingCall = null;
        _unsaidWord = null;
        _pendingWord = (_world.Time + WordDelay, () =>
        {
            NameThing(thing, word, language);
            MaybeCall(recipe, thing.X, WordCallChance);
        });
        return true;
    }

    /// <summary>Shows a thing's word by it and says it, and counts the thing as named this session.</summary>
    private void NameThing(Entity thing, string word, string language)
    {
        var slug = Slugs.For(thing.Recipe!.Name);
        _named.Add(slug);
        var spot = Math.Clamp(thing.X, 0.15, 0.85);
        ShowWord(word, spot, thing.Y);
        SayWord(ClipCatalog.ThingClip(language, slug), word, spot);
    }

    /// <summary>A word's label by its picture: under it, or over it when the picture is low (plants grow from the ground).</summary>
    private void ShowWord(string word, double x, double pictureY) =>
        _world.Add(new Entity
        {
            Id = _world.NextId(), Role = EntityRole.Word, Text = KeyMeanings.ApplyCase(word, upperCase: false),
            X = x, Y = pictureY + WordLabelGap <= MaxWordLabelY ? pictureY + WordLabelGap : pictureY - WordLabelGap,
            Born = _world.Time, Lifetime = 3.5,
        });

    /// <summary>Says a word, or, when its voice is still being made, keeps trying for a little while.</summary>
    private void SayWord(ClipId clip, string word, double x)
    {
        if (_speech.TryGet(clip, word) is { } samples) _mixer.Speak(samples, (x * 2) - 1);
        else _unsaidWord = (clip, word, x, _world.Time + WordVoiceWait);
    }

    private void Respond(InputEvent ev, bool speak)
    {
        var recipe = FamilyOf(ev.ScanCode);
        var column = KeyboardGeometry.Column(ev.ScanCode);
        var midi = Notes.Degree("pentatonic", LowestKeyMidi, (int)Math.Round(column));

        var language = SessionLanguage;
        var meaning = KeyMeanings.For(language, ev.Character);

        if (meaning?.Number is { } n)
        {
            CancelWord();
            ShowGlyph(meaning.Display, ev.X);
            Count(meaning, recipe, ev.X, ev.Y, midi);
            return;
        }

        PlayNote(recipe.Voice, midi, speak ? 0.8 : 0.45, ev.X);
        var made = SpawnOrWake(recipe, ev.X, ev.Y, speak ? 1 : 0.7, ev.Timestamp);
        if (speak) MaybeCall(recipe, ev.X, CallChance);
        // A real thing with a word of the grown-ups' is named the first time it appears; the letter's own word
        // gives way to it that once.
        var named = speak && made is not null && ScheduleThingWord(made);
        if (meaning is null) return;

        ShowGlyph(meaning.Display, ev.X);
        if (!speak || meaning.Clip is null) return;

        Say(meaning.Clip, meaning.FallbackText, ev.X);
        if (!named && _settings.SayWords && meaning.Letter is { } letter) ScheduleWord(language, letter, ev.X, ev.Y);
    }

    /// <summary>Now and then, an animal that has just appeared makes its noise, once speech is done. Only one
    /// noise waits at a time, and none comes sooner than the calm level's gap after the last.</summary>
    private void MaybeCall(Recipe recipe, double x, double chance)
    {
        var shape = recipe.Body.Shape;
        if (!_settings.AnimalNoises || IsWindingDown || IsAsleep) return;
        var slug = Slugs.For(recipe.Name);
        if (!AnimalCalls.HasCall(shape) && ThingCalls?.Has(slug) != true) return;
        if (_pendingCall is not null || _world.Time - _lastCall < _settings.Limits.CallGapSeconds) return;
        if (_callRandom.NextDouble() >= chance) return;
        _pendingCall = (shape, slug, x, _world.Time + CallDelay, _world.Time + CallDelay + CallWait);
    }

    /// <summary>The animal's own call when it has one, else the one its drawing makes.</summary>
    private void Call(Shape shape, string slug, double x)
    {
        var gentle = _settings.Limits.GentleCalls;
        if ((ThingCalls?.For(slug, gentle) ?? AnimalCalls.For(shape, gentle)) is not { } samples) return;
        _lastCall = _world.Time;
        _mixer.Call(samples, (x * 2) - 1);
        AnimalCalled?.Invoke(shape);
    }

    /// <summary>Digits: 0 says zero; 1 up to the calm level's limit make that many things, one at a time,
    /// counting aloud; bigger numbers say the number and make one thing. All of it at the key's place.</summary>
    private void Count(KeyMeaning meaning, Recipe recipe, double x, double y, int midi)
    {
        var n = meaning.Number!.Value;
        if (n > _settings.Limits.CountUpTo)
        {
            SpawnThing(recipe, x, y, 1.2);
            foreach (var step in new[] { 0, 2, 4 })
                PlayNote(recipe.Voice, Notes.Degree("pentatonic", midi, step), 0.5, x);
            if (meaning.Clip is not null) Say(meaning.Clip, meaning.FallbackText, x);
            return;
        }
        if (n == 0)
        {
            SpawnEffect(BuiltInRecipes.Burst, x, PlaceY(recipe, y), 0.5, 1.2);
            PlayNote(recipe.Voice, midi, 0.6, x);
            if (meaning.Clip is not null) Say(meaning.Clip, meaning.FallbackText, x);
            return;
        }

        for (var i = 1; i <= n; i++)
        {
            var count = i;
            var spot = Math.Clamp(x + ((count - ((n + 1) / 2.0)) * 0.06), 0.05, 0.95);
            Schedule((count - 1) * CountInterval, () =>
            {
                SpawnThing(recipe, spot, y + (_random.NextDouble() * 0.1), 1);
                PlayNote(recipe.Voice, Notes.Degree("pentatonic", LowestKeyMidi + 12, count - 1), 0.7, spot);
                var said = KeyMeanings.For(meaning.Language, count.ToString())!;
                Say(said.Clip!, said.FallbackText, spot);
            });
        }
    }

    private void ScheduleWord(string language, char letter, double x, double y)
    {
        var pool = WordPool(language);
        var candidates = pool.Where(c => char.ToUpperInvariant(c.Word[0]) == char.ToUpperInvariant(letter)).ToList();
        if (candidates.Count == 0 && NeverStartsAWord.Contains(letter))
            candidates = [.. pool.Where(c => c.Word.Contains(letter, StringComparison.InvariantCultureIgnoreCase))];
        if (candidates.Count == 0) return;

        var (id, word, recipe) = candidates[_random.Next(candidates.Count)];
        var clip = ClipCatalog.ThingClip(language, id);
        _speech.TryGet(clip, word); // start loading now so it is ready when the pause comes

        // The word brings its own picture; a noise from the key's thing would not match it.
        _pendingCall = null;
        _unsaidWord = null;
        _pendingWord = (_world.Time + WordDelay, () =>
        {
            var spot = Math.Clamp(x, 0.15, 0.85);
            // The word's picture comes up where the letter's key is, with its label by it.
            var picture = SpawnThing(recipe, spot, y, 1.8);
            ShowWord(word, spot, picture.Y);
            _named.Add(id);
            PlayNote(recipe.Voice, Notes.Parse(recipe.Voice.Root), 0.6, spot);
            // A voice made on the fly can take longer than the pause the first time; say it once it is ready.
            SayWord(clip, word, spot);
            MaybeCall(recipe, spot, WordCallChance);
        });
    }

    /// <summary>Every word a letter can bring in a language, each with the thing it names and the recipe that
    /// draws it: the starter words in their order, a grown-up's word for a starter thing in place of the toy's,
    /// then (while such words are on) the grown-ups' words for the real things a key makes now, by slug.</summary>
    private List<(string Id, string Word, Recipe Recipe)> WordPool(string language)
    {
        var words = ThingWords(language);
        var pool = new List<(string Id, string Word, Recipe Recipe)>();
        foreach (var concept in StarterConcepts.All)
        {
            var word = words.TryGetValue(concept.Id, out var byHand) && !string.IsNullOrWhiteSpace(byHand) ? byHand : concept.WordIn(language);
            if (!string.IsNullOrEmpty(word)) pool.Add((concept.Id, word, BuiltInRecipes.ForConcept(concept.Id)));
        }
        if (words.Count == 0 || !_settings.SayThingWords) return pool;
        foreach (var recipe in _world.Families.All)
        {
            var slug = Slugs.For(recipe.Name);
            if (BuiltInRecipes.Concepts.ContainsKey(slug) || pool.Any(c => c.Id == slug)) continue;
            if (words.TryGetValue(slug, out var word) && !string.IsNullOrWhiteSpace(word)) pool.Add((slug, word, recipe));
        }
        return pool;
    }

    /// <summary>One soft burst and one chord; a burst too soon after the last gets a single note instead. The thing
    /// made is <paramref name="family"/>'s, or for keys, the family of the key pressed.</summary>
    private void Mash(InputEvent ev, Recipe? family = null, bool spawn = true)
    {
        var root = Notes.Degree("pentatonic", LowestKeyMidi, (int)(ev.X * 10));
        if (_world.Time - _lastBurst < MinBurstGap)
        {
            PlayNote(BuiltInRecipes.Burst.Voice, root, 0.35, ev.X);
            return;
        }
        _lastBurst = _world.Time;
        var size = Math.Min(1.0 + (ev.Intensity * 0.1), MaxBurstScale);
        SpawnEffect(BuiltInRecipes.Burst, ev.X, ev.Y, size, 1.4);
        foreach (var step in new[] { 0, 2, 4 })
            PlayNote(BuiltInRecipes.Burst.Voice, Notes.Degree("pentatonic", root, step), 0.5, ev.X);
        if (spawn) SpawnOrWake(family ?? FamilyOf(ev.ScanCode), ev.X, ev.Y, 1.2, ev.Timestamp, atFinger: family is not null);
    }

    /// <summary>A tap on something already on screen pops as well as waking it: a sine falling six-fold in 120 ms
    /// (four-fold and softer for babies, whose calls are gentle too), pitched a little higher to the right.</summary>
    private void Pop(double x, bool soft = false)
    {
        var gentle = _settings.Limits.GentleCalls;
        var frequency = PopLow + ((PopHigh - PopLow) * Math.Clamp(x, 0, 1));
        _mixer.Note(frequency, PopVoice, (gentle ? 0.35 : 0.5) * (soft ? 0.6 : 1), (x * 2) - 1, sweepFrom: gentle ? 4 : 6, sweepSeconds: PopSweepSeconds);
        Popped?.Invoke(x);
    }

    private void SleepyNote(double x) =>

        PlayNote(BuiltInRecipes.Palette[2].Voice, Notes.Degree("pentatonic", LowestKeyMidi, (int)(x * 8)), 0.3, x);

    /// <summary>A new thing while the calm level's rate allows; otherwise the thing nearest the key's place wakes
    /// up (one of the same family if there is one close by), or, with nothing close, a small sparkle shows there.
    /// Either way every press gets a visible answer where the key is, without adding to the crowd.</summary>
    /// <returns>The new thing, or null when none was made.</returns>
    private Entity? SpawnOrWake(Recipe recipe, double x, double y, double scale, DateTimeOffset at, bool atFinger = false)
    {
        if (_limiter.TryTake(at))
        {
            var thing = SpawnThing(recipe, x, y, scale, atFinger);
            if (_world.Families.RestyledSlot(recipe) is { } slot) RestyledShown?.Invoke(slot, recipe);
            return thing;
        }
        var placeY = PlaceY(recipe, y, atFinger, scale);
        if (_world.Nearest(x, placeY, WakeRadius, recipe) is { } existing) _world.Wake(existing);
        else SpawnEffect(BuiltInRecipes.Sparkle, x, placeY, 0.6, 1.0);
        return null;
    }

    /// <summary>The height a thing of <paramref name="recipe"/> made at key height <paramref name="y"/> is placed at,
    /// before its jitter: plants grow from the ground, creatures stay at the key's height, kept clear of the hills'
    /// top edge. <paramref name="atFinger"/>: made by a finger, so it comes up under the finger, as a finger expects
    /// (keys map their rows onto the screen loosely): a creature right there, a plant with its head as near the finger
    /// as its roots in the ground allow.</summary>
    private double PlaceY(Recipe recipe, double y, bool atFinger = false, double scale = 1)
    {
        if (!atFinger)
            return recipe.Kind == RecipeKind.Plant ? HighestPlant + (y * 0.2) : Math.Clamp(0.1 + (y * 0.6), 0.08, LowestCreature);
        if (recipe.Kind != RecipeKind.Plant) return Math.Clamp(y, 0.08, LowestCreatureAtFinger);
        // The head is drawn one to 1.6 radii above where the plant meets the ground (ThingSize.DistanceToBody).
        var head = 1.3 * ThingSize.BodyRadius(recipe, scale, _world.Style) * ThingSize.ShortSide(Aspect).Y;
        return Math.Clamp(y + head, HighestPlant, LowestPlant);
    }

    private static SpawnLimiter LimiterFor(CalmLimits limits) =>
        new(limits.NewThingsPerSecond, burst: limits.NewThingsPerSecond < 1 ? 1 : 2 * limits.NewThingsPerSecond);

    private void ShowGlyph(string display, double x) =>
        _world.Add(new Entity
        {
            Id = _world.NextId(), Role = EntityRole.Letter, Text = KeyMeanings.ApplyCase(display, _settings.UpperCase),
            X = Math.Clamp(x, 0.12, 0.88), Y = 0.3, Born = _world.Time, Lifetime = 2.2,
        });

    private void Say(ClipId clip, string? fallbackText, double x)
    {
        if (_speech.TryGet(clip, fallbackText) is { } samples)
            _mixer.Speak(samples, (x * 2) - 1);
    }

    private Entity SpawnThing(Recipe recipe, double x, double y, double scale, bool atFinger = false)
    {
        // Plants grow from the ground; creatures stay where the key is, kept clear of the hills' top edge.
        var jitter = (_random.NextDouble() - 0.5) * (atFinger ? 0.02 : 0.04);
        var placeY = recipe.Kind == RecipeKind.Plant
            ? PlaceY(recipe, y, atFinger, scale) + (jitter * 0.5)
            : Math.Clamp(PlaceY(recipe, y, atFinger, scale) + jitter, 0.08, atFinger ? LowestCreatureAtFinger : LowestCreature);
        var placeX = Math.Clamp(x + jitter, 0.03, 0.97);
        if (recipe.Kind != RecipeKind.Effect) (placeX, placeY) = FreeSpot(placeX, placeY, recipe.Kind == RecipeKind.Plant, atFinger);
        return _world.Add(new Entity
        {
            Id = _world.NextId(), Role = recipe.Kind == RecipeKind.Effect ? EntityRole.Effect : EntityRole.Thing,
            Recipe = recipe, X = placeX, Y = placeY,
            Born = _world.Time, Scale = scale, Phase = _random.NextDouble(),
            Lifetime = recipe.Kind == RecipeKind.Effect ? 6 : double.PositiveInfinity,
        });
    }

    /// <summary>How close, in short sides of the screen, two things' middles may come before the new one is moved aside.</summary>
    public const double ClearRadius = 0.16;

    /// <summary>A spot near (<paramref name="x"/>, <paramref name="y"/>) where the new thing does not cover one already
    /// there: the spot itself when it is clear, else the nearest clear one, up or down first (the key's column is
    /// where it belongs), then a little to the side. When nothing near is clear, the spot farthest from the others.
    /// In run 16 (2026-11-22) a dog landed on a bean and a sheep on an apple, because every thing came up exactly
    /// at its key. A thing made by a finger moves only a little, so it stays under the finger.</summary>
    private (double X, double Y) FreeSpot(double x, double y, bool plant, bool atFinger = false)
    {
        var others = _world.Live.Where(e => e.Role == EntityRole.Thing && e.IsPersistent && !e.IsRetiring).ToList();
        if (others.Count == 0) return (x, y);
        var (sx, sy) = ThingSize.ShortSide(Aspect);
        double Nearest(double cx, double cy) => others.Min(e => Math.Sqrt(Math.Pow((e.X - cx) / sx, 2) + Math.Pow((e.Y - cy) / sy, 2)));
        var (low, high) = plant ? (0.72, LowestPlant) : (0.08, atFinger ? LowestCreatureAtFinger : LowestCreature);
        double[] ups = atFinger ? (plant ? [0, -0.03, 0.03] : [0, -0.05, 0.05]) : plant ? [0, -0.06, 0.06] : [0, -0.1, 0.1, -0.2, 0.2];
        double[] sides = atFinger ? [0, -0.04, 0.04] : [0, -0.06, 0.06, -0.12, 0.12];
        var best = (X: x, Y: y);
        var bestRoom = Nearest(x, y);
        if (bestRoom >= ClearRadius) return best;
        foreach (var dx in sides)
            foreach (var dy in ups)
            {
                var spot = (X: Math.Clamp(x + dx, 0.03, 0.97), Y: Math.Clamp(y + dy, low, high));
                var room = Nearest(spot.X, spot.Y);
                if (room >= ClearRadius) return spot;
                if (room > bestRoom) (best, bestRoom) = (spot, room);
            }
        return best;
    }

    private void SpawnEffect(Recipe recipe, double x, double y, double scale, double lifetime) =>
        _world.Add(new Entity
        {
            Id = _world.NextId(), Role = EntityRole.Effect, Recipe = recipe, X = x, Y = y,
            Born = _world.Time, Scale = scale, Phase = _random.NextDouble(), Lifetime = lifetime,
        });

    private void PlayNote(Voice voice, int midi, double velocity, double x) =>
        _mixer.Note(Notes.Frequency(midi), voice, velocity, (x * 2) - 1);

    /// <summary>The same key always makes the same family of thing, though the director may restyle the family.</summary>
    private Recipe FamilyOf(int scanCode)
    {
        _world.Families.Use((uint)scanCode);
        return _world.Families.For((uint)scanCode);
    }

    private void Schedule(double delay, Action action)
    {
        if (delay <= 0) action();
        else _scheduled.Add((_world.Time + delay, action));
    }

    private void CancelScheduled()
    {
        CancelCounting();
        CancelWord();
        _pendingCall = null;
    }

    private void CancelCounting() => _scheduled.Clear();

    private void CancelWord() => (_pendingWord, _unsaidWord) = (null, null);
}
