using System.Diagnostics;
using Keypuncher.Core;
using AppLog = Keypuncher.Core.Log;

namespace Keypuncher.Director;

/// <summary>One line of the director's log: what it was asked, what came of it, or why it could not run.
/// <paramref name="Slot"/> is -1 for a scene step, whose result is in <paramref name="Scene"/>. <paramref name="TimedOut"/>
/// marks a request the model gave no answer to before the request was given up (an HTTP timeout, say).</summary>
public sealed record DirectorLogEntry(DateTime At, int Slot, DirectorOutcome? Outcome, string? Error, SceneOutcome? Scene = null,
    bool TimedOut = false)
{
    /// <summary>One line per attempt, for the grown-ups' page and the log file.</summary>
    public IEnumerable<string> Lines(string timeFormat = "HH:mm")
    {
        var at = At.ToString(timeFormat);
        if (TimedOut)
        {
            yield return $"{at}  no answer from the model in time{(Slot >= 0 ? $" for key family {Slot}" : " for the scene step")}; trying again soon";
            yield break;
        }
        if (Error is { } error)
        {
            yield return $"{at}  could not reach the model: {error}";
            yield break;
        }
        if (Scene is { } scene)
        {
            foreach (var a in scene.Attempts)
                yield return a.Refused is null
                    ? $"{at}  scene: {a.Tried}. {scene.Scene?.Fact ?? a.Fact}"
                    : $"{at}  scene turned down: {a.Tried} ({a.Refused}){(a.Check is { } c ? $"; checker said \"{c.WhatItIs}\"" : "")}";
            if (!scene.Accepted) yield return $"{at}  scene unchanged; trying again soon";
            yield break;
        }
        foreach (var a in Outcome!.Attempts)
            yield return a.Refused is null
                ? $"{at}  key family {Slot}: {a.Subject}. {a.Fact}{(a.Note is { } note ? $" ({note})" : "")}"
                : $"{at}  turned down for key family {Slot}: {a.Subject} ({a.Refused}){(a.Check is { } c ? $"; checker said \"{c.WhatItIs}\"" : "")}";
        if (!Outcome.Accepted) yield return $"{at}  key family {Slot} unchanged; trying again soon";
    }
}

/// <summary>
/// The director loop. It keeps the local model busy with two jobs, one request at a time: every
/// <see cref="CalmLimits.RestyleMinutes"/> it asks the <see cref="RealThingDirector"/> for a real thing for one key
/// family, and every <see cref="CalmLimits.SceneMinutes"/> it asks the <see cref="SceneDirector"/> for the scene's
/// next step (a real place, its weather, the time of day moving on). When both are due, the one waiting longer goes.
/// Families still holding an invented built-in thing go first, the one the child has pressed most of all; after
/// that, a thing that really grows into something becomes it (tadpole, then frog), and otherwise the family
/// changed longest ago is next.
/// Call <see cref="Update"/> from the UI thread each frame; the model runs on the thread pool and its answer is
/// applied on a later <see cref="Update"/>, so the reflex loop never waits for it.
/// </summary>
/// <param name="creatureCategories">What a creature family may be asked for, drawn evenly; defaults to
/// <see cref="CreatureMix"/>.</param>
/// <param name="scenes">Changes the scene; without one the scene stays.</param>
public sealed class DirectorLoop(RealThingDirector director, Random? random = null, IReadOnlyList<RealCategory>? creatureCategories = null,
    SceneDirector? scenes = null) : IDisposable
{
    /// <summary>The first family request comes this long into play, so starting the toy is not when things change;
    /// a request that came back empty is tried again this long after.</summary>
    public const double FirstAfterSeconds = 30;
    /// <summary>The first scene step comes this long into play (or sooner if the calm level's interval is shorter),
    /// so even a short play sees the world move.</summary>
    public const double FirstSceneAfterSeconds = 60;
    public const int LogLength = 16;
    /// <summary>Places the scene has been, remembered so it moves on somewhere new.</summary>
    public const int RecentPlaces = 8;
    /// <summary>How many of the weathers usual at the place a weather step offers the model, drawn at random.</summary>
    public const int WeathersOffered = 2;
    /// <summary>After this many steps at one place the next step is always a journey.</summary>
    public const int StepsBeforeJourney = 3;
    /// <summary>How many lasting refusals the loop remembers through a play, newest first.</summary>
    public const int RememberedRefusals = 40;
    /// <summary>How many times one family is asked to grow into one thing before the loop stops asking this play.
    /// On the phone (2026-12-20) "dandelion grows into puffball" was refused 125 times in a row (a puffball is a
    /// fungus, which the checker turns down), and since a growing family always goes first nothing else changed.</summary>
    public const int GrowthTries = 2;
    /// <summary>A request still unanswered after this long is given up, whatever the model client does. On the phone
    /// one call never came back (its answer was lost on the way; the client's own time limit never fired) and the
    /// director, waiting for it, asked nothing for over three hours. A request is several calls (author, checker,
    /// another try), each with its own 90 s limit, so this is well past what a slow but working one takes.</summary>
    public TimeSpan GiveUpAfter { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>A growth the child asked for by tapping goes ahead of the usual turn at most this often (seconds), so a
    /// child tapping everything cannot keep the model from its other work.</summary>
    public const double WantedGap = 60;

    /// <summary>Plain names for the built-in animals whose recipe names are shorthand.</summary>
    private static readonly Dictionary<string, string> PlainNames = new()
    {
        ["rex"] = "tyrannosaurus rex",
        ["longneck"] = "brontosaurus",
    };

    private readonly Random _random = random ?? new Random();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<DirectorLogEntry> _log = [];
    private readonly List<string> _places = [];
    private readonly List<TurnedDown> _turnedDown = [];
    private readonly Dictionary<int, List<string>> _been = [];
    private readonly Dictionary<(int Slot, string Into), int> _growthFailed = [];
    private Task<DirectorOutcome>? _family;
    private Task<SceneOutcome>? _scene;
    /// <summary>The question running for what a thing grows into, and which family and name it is for.</summary>
    private Task<string?>? _growthQuestion;
    private (int Slot, string Name)? _questionFor;
    /// <summary>Next stages the model named and the checker confirmed this play, by tidied name.</summary>
    private readonly Dictionary<string, string> _learned = [];
    /// <summary>Names whose next stage has been asked for this play, so each is asked once.</summary>
    private readonly HashSet<string> _askedGrowth = [];
    private (int Slot, Recipe Was)? _asked;
    private Scene? _sceneWas;
    private double? _familyDue, _sceneDue;
    private int? _wanted;
    private double _wantedAskedAt = double.NegativeInfinity;
    private int _stepsHere;
    private bool _lastWasScene;
    private readonly Stopwatch _familyClock = new(), _sceneClock = new(), _questionClock = new();

    public string ModelName => director.ModelName;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<DirectorLogEntry> Log => _log;

    /// <summary>Picks turned down this play for reasons that still hold, newest first; every request is told of them.</summary>
    public IReadOnlyList<TurnedDown> Refused => _turnedDown;

    public bool Busy => _family is not null || _scene is not null || _growthQuestion is not null;

    /// <summary>Raised on the UI thread when the model has named, and the checker confirmed, what a thing grows into
    /// (name, next stage), for the toy to grow it by taps.</summary>
    public event Action<string, string>? GrowthLearned;

    /// <summary>What <paramref name="recipe"/> grows into next, if anyone knows: the director's pick said so and the
    /// checker confirmed it, the model was asked this play, or it is in the <see cref="GrowthBook"/>.</summary>
    public string? IntoOf(Recipe recipe) =>
        recipe.GrowsInto ?? _learned.GetValueOrDefault(Key(recipe.Name)) ?? GrowthBook.Of(recipe.Name);

    /// <summary>Raised on the UI thread when a family has been restyled.</summary>
    public event Action<int, Recipe>? Restyled;

    /// <summary>Raised on the UI thread right after <see cref="Restyled"/>, with the category the request asked for
    /// (a thing growing into what it becomes is asked for as an animal or a plant, by its kind).</summary>
    public event Action<Recipe, RealCategory>? Picked;

    /// <summary>Raised on the UI thread with a line for the log file: each request as it goes out, and each line of
    /// what came of it.</summary>
    public event Action<string>? Noted;

    /// <summary>The child keeps tapping one of family <paramref name="slot"/>'s things: its growth into what it becomes
    /// is asked for next, ahead of the usual turn (at most every <see cref="WantedGap"/> seconds), if it may grow.</summary>
    public void WantGrowth(int slot) => _wanted = slot;

    /// <param name="world">The world whose families and scene change.</param>
    /// <param name="limits">How often each job comes round.</param>
    /// <param name="enabled">False while the director is switched off or the child is asleep: nothing new
    /// is asked, though an answer already on its way is still used.</param>
    public void Update(World world, CalmLimits limits, bool enabled)
    {
        if (_family is { IsCompleted: true } family) Finish(world, family, limits);
        else if (_family is not null && _familyClock.Elapsed >= GiveUpAfter) GiveUp(world, limits, scene: false);
        if (_growthQuestion is { IsCompleted: true } question) Finish(question);
        else if (_growthQuestion is not null && _questionClock.Elapsed >= GiveUpAfter)
        {
            AppLog.Warn("director", $"growth question: still no answer after {_questionClock.Elapsed.TotalSeconds:0} s; giving it up");
            _growthQuestion = null;
            _questionFor = null;
        }
        if (_scene is { IsCompleted: true } scene) Finish(world, scene, limits);
        else if (_scene is not null && _sceneClock.Elapsed >= GiveUpAfter) GiveUp(world, limits, scene: true);
        if (!enabled || Busy) return;

        _familyDue ??= world.Time + Math.Min(FirstAfterSeconds, limits.RestyleMinutes * 60);
        _sceneDue ??= world.Time + Math.Min(FirstSceneAfterSeconds, limits.SceneMinutes * 60);
        // The job waiting longer goes; when both are due together (as in test mode), they take turns.
        var sceneFirst = scenes is not null && world.Time >= _sceneDue && (_sceneDue < _familyDue || (_sceneDue == _familyDue && !_lastWasScene));
        if (sceneFirst)
        {
            _sceneDue = world.Time + (limits.SceneMinutes * 60);
            var sceneRequest = NextSceneRequest(world);
            Note($"asking for a scene step ({sceneRequest.Change}) from {world.Scene}");
            _lastWasScene = true;
            _sceneWas = world.Scene;
            var sceneToken = _stop.Token;
            _sceneClock.Restart();
            _scene = Task.Run(() => scenes!.ProposeAsync(sceneRequest, sceneToken), sceneToken);
            return;
        }
        // The child keeps tapping a thing whose next stage nobody knows: ask what it grows into first, once a play.
        if (_wanted is { } q && GrowthQuestion(world.Families, q) is { } name)
        {
            _wanted = null;
            _askedGrowth.Add(Key(name));
            _questionFor = (q, name);
            Note($"key family {q}: the child keeps tapping {name}; asking what it grows into");
            var questionToken = _stop.Token;
            _questionClock.Restart();
            _growthQuestion = Task.Run(() => director.GrowthOfAsync(name, questionToken), questionToken);
            return;
        }
        var wanted = _wanted is { } w && world.Time - _wantedAskedAt >= WantedGap ? GrowthRequest(world.Families, w) : null;
        _wanted = null;
        if (wanted is null && world.Time < _familyDue) return;

        DirectorRequest? request;
        if (wanted is not null)
        {
            // Out of turn: the usual turn keeps its time.
            _wantedAskedAt = world.Time;
            request = wanted;
            Note($"key family {wanted.Slot}: the child keeps tapping {wanted.Current}");
        }
        else
        {
            _familyDue = world.Time + (limits.RestyleMinutes * 60);
            request = NextRequest(world.Families, world.Scene);
        }
        if (request is null) return;
        _asked = (request.Slot, world.Families[request.Slot]);
        _lastWasScene = false;
        Note(request.GrowInto is { } next
            ? $"asking key family {request.Slot} to grow from {request.Current} into {next}"
            : $"asking key family {request.Slot} ({request.Current ?? world.Families[request.Slot].Name}) for {RealThingPick.Describe(request.Category).Split(':')[0]} {request.Place}");
        var token = _stop.Token;
        _familyClock.Restart();
        _family = Task.Run(() => director.ProposeAsync(request, token), token);
    }

    /// <summary>The scene step to ask for: what kind of step, the scene now, where it has been, and the real things in
    /// the world. A small model left to choose only ever moves the clock on, so the loop chooses the kind: a journey
    /// from the starting meadow and after <see cref="StepsBeforeJourney"/> steps at one place, otherwise mostly the
    /// weather or the time of day, now and then a journey early. The weather must suit this month at the place, and
    /// only one step in twenty may bring weather that is rare there now. The time of day follows the real hour, which
    /// play starts at, so it only moves on when the hour does.</summary>
    public SceneRequest NextSceneRequest(World world)
    {
        var things = world.Families.All
            .Where((r, i) => !KeyFamilies.CanRestyle(i) || world.Families.ChangedAt(i) is not null)
            .Select(r => PlainNames.GetValueOrDefault(r.Name, r.Name))
            .Distinct()
            .OrderBy(_ => _random.Next())
            .Take(12)
            .ToList();
        var month = DateTime.Now.Month;
        var rare = _random.NextDouble() < Climates.RareChance;
        var change = ChooseChange(world.Scene, _stepsHere, _random.NextDouble(), Scene.ForHour(DateTime.Now.Hour));
        List<Weather>? offer = change == SceneChange.Weather
            ? [.. SceneRequest.Changes(world.Scene, month, rare).OrderBy(_ => _random.Next()).Take(WeathersOffered)]
            : null;
        return new SceneRequest(world.Scene, [.. _places.Where(p => !SceneRules.SamePlace(p, world.Scene.Place))], things,
            change, Month: month, Rare: rare, Offer: offer);
    }

    /// <summary>The kind of step to take from <paramref name="current"/> after <paramref name="stepsHere"/> steps at
    /// its place, for a roll between 0 and 1.</summary>
    /// <param name="clock">The time of day the real hour gives. A time step is only taken when the sky is behind it, so
    /// the sky keeps to the window: on 2026-11-08 an evening play's first step wrapped evening round to dawn, and the
    /// next play started at evening again. Null lets time move freely (the Sandbox bench).</param>
    public static SceneChange ChooseChange(Scene current, int stepsHere, double roll, TimeOfDay? clock = null) =>
        current.Place is null || stepsHere >= StepsBeforeJourney || roll < 0.2 ? SceneChange.Journey
        : roll < 0.6 || clock == current.TimeOfDay ? SceneChange.Weather
        : SceneChange.Time;

    /// <summary>The next family to restyle and what to ask for it; null if no family may change.</summary>
    /// <param name="scene">The scene now: half the requests for a living animal or a plant ask for one found there.</param>
    public DirectorRequest? NextRequest(KeyFamilies families, Scene? scene = null)
    {
        var slots = Enumerable.Range(0, families.Count).Where(KeyFamilies.CanRestyle).ToList();
        if (slots.Count == 0) return null;

        var existing = Existing(families);

        // The family the child has used most goes first, so a change is one the child will see; ties at random.
        var invented = slots.Where(i => families.ChangedAt(i) is null).OrderBy(_ => _random.Next()).ToList();
        if (invented.Count > 0)
        {
            var slot = invented.MaxBy(families.Uses);
            return Ask(slot, families[slot].Kind, null, existing, scene);
        }

        // A thing grows into what it becomes, unless that would go back to what the family was this play or copy
        // something already in the world: then it changes like any other.
        var growing = slots.Where(i => MayGrow(families, i, existing)).OrderBy(i => families.ChangedAt(i)).ToList();
        if (growing.Count > 0) return Grow(families, growing[0], existing);
        var pick = slots.OrderBy(i => families.ChangedAt(i)).First();
        return Ask(pick, families[pick].Kind, families[pick].Name, existing, scene);
    }

    /// <summary>The request for family <paramref name="slot"/> to grow into what it becomes; null if it may not
    /// (nothing to grow into, it would grow back, or this growth was refused <see cref="GrowthTries"/> times).</summary>
    public DirectorRequest? GrowthRequest(KeyFamilies families, int slot)
    {
        if (!KeyFamilies.CanRestyle(slot) || families.ChangedAt(slot) is null) return null;
        var existing = Existing(families);
        return MayGrow(families, slot, existing) ? Grow(families, slot, existing) : null;
    }

    /// <summary>The name to ask the next stage of for family <paramref name="slot"/>: null if it may not change, its
    /// next stage is already known, or it was asked this play.</summary>
    public string? GrowthQuestion(KeyFamilies families, int slot)
    {
        if (!KeyFamilies.CanRestyle(slot) || families.ChangedAt(slot) is null) return null;
        var recipe = families[slot];
        return IntoOf(recipe) is null && !_askedGrowth.Contains(Key(recipe.Name)) ? recipe.Name : null;
    }

    private void Finish(Task<string?> done)
    {
        var (slot, name) = _questionFor!.Value;
        _growthQuestion = null;
        _questionFor = null;
        string? into = null;
        try
        {
            into = done.Result;
        }
        catch (Exception e) when (e is AggregateException or OperationCanceledException)
        {
            AppLog.Warn("director", $"growth question about {name} failed", e);
        }
        if (into is null)
        {
            Note($"key family {slot}: no next stage for {name}");
            return;
        }
        _learned[Key(name)] = into;
        Note($"key family {slot}: {name} grows into {into}");
        GrowthLearned?.Invoke(name, into);
        // Ask for the grown form at once, so it can be ready while the child is still tapping.
        _wanted = slot;
        _wantedAskedAt = double.NegativeInfinity;
    }

    private static List<string> Existing(KeyFamilies families) => families.All
        .Where((r, i) => !KeyFamilies.CanRestyle(i) || families.ChangedAt(i) is not null)
        .Select(r => PlainNames.GetValueOrDefault(r.Name, r.Name))
        .Distinct()
        .ToList();

    private bool MayGrow(KeyFamilies families, int slot, IReadOnlyList<string> existing) =>
        IntoOf(families[slot]) is { } into && !GrowsBack(slot, families[slot].Name, into, existing)
        && !RealThingRules.GrowsBackwards(families[slot].Name, into)
        && _growthFailed.GetValueOrDefault((slot, Key(into))) < GrowthTries;

    private DirectorRequest Grow(KeyFamilies families, int slot, IReadOnlyList<string> existing)
    {
        var current = families[slot];
        return new DirectorRequest(slot, current.Kind, current.Name, existing, IntoOf(current),
            current.Kind == RecipeKind.Plant ? RealCategory.Plant : RealCategory.Animal, Been: Been(slot));
    }

    /// <summary>Whether family <paramref name="slot"/>, now <paramref name="now"/>, growing into <paramref name="into"/>
    /// would go back to something it was this play or copy something already in the world.</summary>
    private bool GrowsBack(int slot, string now, string into, IReadOnlyList<string> existing) =>
        RealThingRules.GrewFrom(into, new DirectorRequest(slot, RecipeKind.Creature, now, existing, Been: Been(slot)));

    private static string Key(string name) => name.Trim().ToLowerInvariant();

    /// <summary>Lets go of a request that has run past <see cref="GiveUpAfter"/>: its task is left to end on its own
    /// (its answer, if one ever comes, is ignored) and the job is due again soon, as after a timeout.</summary>
    private void GiveUp(World world, CalmLimits limits, bool scene)
    {
        if (scene)
        {
            AppLog.Warn("director", $"scene step: still no answer after {_sceneClock.Elapsed.TotalSeconds:0} s; giving it up");
            _scene = null;
            _sceneWas = null;
            AddLog(new DirectorLogEntry(DateTime.Now, -1, null, null, TimedOut: true));
            _sceneDue = world.Time + Math.Min(FirstAfterSeconds, limits.SceneMinutes * 60);
            return;
        }
        var slot = _asked?.Slot ?? -1;
        AppLog.Warn("director", $"key family {slot}: still no answer after {_familyClock.Elapsed.TotalSeconds:0} s; giving it up");
        _family = null;
        _asked = null;
        AddLog(new DirectorLogEntry(DateTime.Now, slot, null, null, TimedOut: true));
        _familyDue = world.Time + Math.Min(FirstAfterSeconds, limits.RestyleMinutes * 60);
    }

    /// <summary>What family <paramref name="slot"/> has been this play, oldest first.</summary>
    private IReadOnlyList<string> Been(int slot) => _been.TryGetValue(slot, out var names) ? [.. names] : [];

    /// <summary>A request with a category drawn at random, so the picks range widely, for something that belongs
    /// where the scene is; with no scene, a place drawn at random too.</summary>
    private DirectorRequest Ask(int slot, RecipeKind kind, string? current, IReadOnlyList<string> existing, Scene? scene)
    {
        var category = kind == RecipeKind.Plant ? RealCategory.Plant : Pick(creatureCategories ?? CreatureMix);
        var place = scene is not null ? HerePlace(scene, category) : Pick(Places[category]);
        // Only a real, named place is checked: the starting meadow is nowhere in particular.
        return new DirectorRequest(slot, kind, current, existing, Category: category, Place: place,
            Here: scene?.Place is { } named ? $"at {named}" : null, Landscape: scene?.Landscape, Been: Been(slot), TurnedDownBefore: [.. _turnedDown]);
    }

    /// <summary>Where the scene is, as a request's place: "that really lives at Reynisfjara, Iceland". An extinct
    /// animal can't be there now, so it is one that lived somewhere that looks like it.</summary>
    public static string HerePlace(Scene scene, RealCategory category)
    {
        var at = scene.Place is { } named ? $"at {named}" : Scene.Describe(scene.Landscape);
        return category switch
        {
            RealCategory.Animal => $"that really lives {at}",
            RealCategory.Plant => $"that really grows {at}",
            RealCategory.ExtinctAnimal => $"that once lived {Scene.Describe(scene.Landscape)}",
            RealCategory.Vehicle => $"that people really use {at}",
            _ => $"that a child might really have {at}",
        };
    }

    /// <summary>The places a request for <paramref name="category"/> may name.</summary>
    public static IReadOnlyList<string> PlacesFor(RealCategory category) => Places[category];

    private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    /// <summary>A creature family is mostly animals: half alive today, a fifth extinct, the rest vehicles and objects.</summary>
    public static readonly IReadOnlyList<RealCategory> CreatureMix =
    [
        RealCategory.Animal, RealCategory.Animal, RealCategory.Animal, RealCategory.Animal, RealCategory.Animal,
        RealCategory.ExtinctAnimal, RealCategory.ExtinctAnimal, RealCategory.Vehicle, RealCategory.Vehicle, RealCategory.Object,
    ];

    /// <summary>Where each kind of thing may be found; one is put in each request.</summary>
    private static readonly Dictionary<RealCategory, string[]> Places = new()
    {
        [RealCategory.Animal] =
        [
            "on a farm", "in a forest", "in a pond", "in the sea", "in a jungle", "in the desert", "in the Arctic",
            "on the African savanna", "in a garden", "in a river", "in the mountains", "in Iceland", "in Australia",
            "in South America", "on a beach", "in the Antarctic", "in a meadow",
        ],
        [RealCategory.ExtinctAnimal] =
        [
            "from the time of the dinosaurs", "from the Ice Age", "that swam in the sea in the time of the dinosaurs",
            "that flew in the time of the dinosaurs", "that died out in the last few hundred years",
            "from millions of years ago, before the dinosaurs",
        ],
        [RealCategory.Plant] =
        [
            "in a garden", "in a forest", "in a vegetable patch", "in a meadow", "in an orchard", "by a pond",
            "in the desert", "in Iceland", "in a jungle", "on a farm", "in the mountains", "by the sea",
        ],
        [RealCategory.Vehicle] = ["on the road", "on rails", "on the water", "in the sky", "on a farm", "on a building site", "in a town"],
        [RealCategory.Object] = ["in a kitchen", "at the beach", "in a playground", "in a garden", "at bedtime", "at a birthday party"],
    };

    private void Finish(World world, Task<DirectorOutcome> done, CalmLimits limits)
    {
        var (slot, was) = _asked!.Value;
        _family = null;
        _asked = null;
        var took = _familyClock.Elapsed.TotalSeconds;
        if (done.IsCanceled)
        {
            // Cancelled by us only when the loop is being disposed; any other cancellation is the model taking too
            // long (an HTTP timeout surfaces as a cancelled task), which used to vanish from the log.
            if (_stop.IsCancellationRequested) return;
            AppLog.Warn("director", $"key family {slot}: no answer after {took:0.0} s");
            AddLog(new DirectorLogEntry(DateTime.Now, slot, null, null, TimedOut: true));
            _familyDue = world.Time + Math.Min(FirstAfterSeconds, limits.RestyleMinutes * 60);
            return;
        }
        if (done.Exception is { } e)
        {
            AppLog.Error("director", $"key family {slot}: the request failed after {took:0.0} s", e.GetBaseException());
            AddLog(new DirectorLogEntry(DateTime.Now, slot, null, e.GetBaseException().Message));
            // An unreachable model is not asked again at once, however fast the director is set to go.
            _familyDue = world.Time + Math.Max(FirstAfterSeconds, limits.RestyleMinutes * 60);
            return;
        }

        var outcome = done.Result;
        AddLog(new DirectorLogEntry(DateTime.Now, slot, outcome, null));
        Remember(outcome);
        if (!outcome.Accepted && outcome.Request.GrowInto is { } into)
        {
            var tries = _growthFailed[(slot, Key(into))] = _growthFailed.GetValueOrDefault((slot, Key(into))) + 1;
            if (tries >= GrowthTries) Note($"key family {slot} will not be asked to grow into {into} again this play ({tries} tries came to nothing)");
        }
        Note($"key family {slot}: {(outcome.Accepted ? "accepted" : "nothing accepted")} after {outcome.Attempts.Count} {(outcome.Attempts.Count == 1 ? "try" : "tries")} in {took:0.0} s");
        // Nothing usable came back: try again (another category and place, maybe another family) shortly,
        // rather than leaving the family as it is for a whole interval.
        _familyDue = world.Time + Math.Min(outcome.Accepted ? double.MaxValue : FirstAfterSeconds, limits.RestyleMinutes * 60);
        if (outcome.Recipe is not { } recipe) return;
        // A fresh world, or another change, since the request was made: the answer is for something gone.
        if (!ReferenceEquals(world.Families[slot], was))
        {
            Note($"{recipe.Name} dropped: key family {slot} changed while the model was answering");
            return;
        }
        if (!world.Families.Restyle(slot, recipe, world.Time))
        {
            Note($"{recipe.Name} dropped: key family {slot} may not change");
            return;
        }
        AppLog.Info("director", $"key family {slot} is now {recipe.Name} ({recipe.Category ?? outcome.Request.Category}, was {was.Name})");
        AppLog.Debug("director", $"key family {slot} recipe: {recipe}");
        if (!_been.TryGetValue(slot, out var been)) _been[slot] = been = [];
        been.Add(was.Name);
        Restyled?.Invoke(slot, recipe);
        Picked?.Invoke(recipe, recipe.Category ?? outcome.Request.Category);
    }

    /// <summary>Keeps the refusals from <paramref name="outcome"/> that still hold, so no later request this play asks
    /// the checker about them again; a scene refusal is kept only while the scene is there, which the request checks.</summary>
    private void Remember(DirectorOutcome outcome)
    {
        foreach (var lasting in outcome.Attempts.Select(a => a.Lasting).OfType<TurnedDown>())
        {
            _turnedDown.RemoveAll(t => RealThingRules.SameThing(t.Name, lasting.Name) && t.Here == lasting.Here);
            _turnedDown.Insert(0, lasting);
        }
        if (_turnedDown.Count > RememberedRefusals) _turnedDown.RemoveRange(RememberedRefusals, _turnedDown.Count - RememberedRefusals);
    }

    private void Finish(World world, Task<SceneOutcome> done, CalmLimits limits)
    {
        var was = _sceneWas;
        _scene = null;
        _sceneWas = null;
        var took = _sceneClock.Elapsed.TotalSeconds;
        if (done.IsCanceled)
        {
            if (_stop.IsCancellationRequested) return;
            AppLog.Warn("director", $"scene step: no answer after {took:0.0} s");
            AddLog(new DirectorLogEntry(DateTime.Now, -1, null, null, TimedOut: true));
            _sceneDue = world.Time + Math.Min(FirstAfterSeconds, limits.SceneMinutes * 60);
            return;
        }
        if (done.Exception is { } e)
        {
            AppLog.Error("director", $"scene step: the request failed after {took:0.0} s", e.GetBaseException());
            AddLog(new DirectorLogEntry(DateTime.Now, -1, null, e.GetBaseException().Message));
            _sceneDue = world.Time + Math.Max(FirstAfterSeconds, limits.SceneMinutes * 60);
            return;
        }

        var outcome = done.Result;
        AddLog(new DirectorLogEntry(DateTime.Now, -1, null, null, outcome));
        Note($"scene step: {(outcome.Accepted ? "accepted" : "nothing accepted")} after {outcome.Attempts.Count} {(outcome.Attempts.Count == 1 ? "try" : "tries")} in {took:0.0} s");
        _sceneDue = world.Time + Math.Min(outcome.Accepted ? double.MaxValue : FirstAfterSeconds, limits.SceneMinutes * 60);
        if (outcome.Scene is not { } scene) return;
        if (world.Scene != was)
        {
            Note($"scene step to {scene} dropped: the scene changed while the model was answering");
            return;
        }
        _stepsHere = SceneRules.SamePlace(world.Scene.Place, scene.Place) ? _stepsHere + 1 : 0;
        if (world.Scene.Place is { } left && !SceneRules.SamePlace(left, scene.Place))
        {
            _places.Insert(0, left);
            if (_places.Count > RecentPlaces) _places.RemoveAt(_places.Count - 1);
        }
        world.SetScene(scene);
        AppLog.Info("director", $"scene is now {scene} (was {was}); {_stepsHere} steps at this place");
    }

    private void Note(string line) => Noted?.Invoke($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}");

    private void AddLog(DirectorLogEntry entry)
    {
        if (Noted is { } noted)
            foreach (var line in entry.Lines("yyyy-MM-dd HH:mm:ss")) noted(line);
        _log.Insert(0, entry);
        if (_log.Count > LogLength) _log.RemoveAt(_log.Count - 1);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
