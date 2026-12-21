namespace Keypuncher.Core;

/// <summary>
/// The landscape: live entities plus the "baked" ones that were pushed out by the cap and are now
/// part of the painted background. How many things stay live, and how many of them move, comes from
/// <see cref="Limits"/>. Single-threaded; the app ticks it from the UI thread.
/// </summary>
public sealed class World
{
    public const int MaxBaked = 5000;
    /// <summary>A thing pushed out by the cap fades for this long before it joins the background.</summary>
    public const double RetireSeconds = 2;
    /// <summary>While <see cref="Quiet"/>, things settle this many times faster.</summary>
    private const double QuietSettleFactor = 3;

    private readonly List<Entity> _live = [];
    private readonly List<Entity> _baked = [];
    private readonly List<Entity> _awake = [];
    private long _nextId = 1;

    public World() => Families.Changed += () => Dirty = true;

    public double Time { get; private set; }
    public IReadOnlyList<Entity> Live => _live;
    /// <summary>Append-only between <see cref="Load"/> and <see cref="Clear"/> calls, so a renderer can
    /// paint only the new tail; trimming from the front bumps <see cref="BakedGeneration"/>.</summary>
    public IReadOnlyList<Entity> Baked => _baked;
    public int BakedGeneration { get; private set; }
    /// <summary>True when something that is saved has changed since <see cref="MarkSaved"/>.</summary>
    public bool Dirty { get; private set; }

    /// <summary>What each key and screen spot makes; saved with the world.</summary>
    public KeyFamilies Families { get; } = new();

    /// <summary>The backdrop: where the world is, the time of day and the weather; saved with the world.</summary>
    public Scene Scene { get; private set; } = Scene.Default;
    /// <summary>The scene before the last change, which the renderer fades out of; null once there is none.</summary>
    public Scene? PreviousScene { get; private set; }
    /// <summary>World time of the last scene change.</summary>
    public double SceneChangedAt { get; private set; } = double.NegativeInfinity;

    public CalmLimits Limits { get; set; } = CalmLimits.Toddler;
    /// <summary>How things are drawn; chosen by the same calm level as <see cref="Limits"/>.</summary>
    public ArtStyle Style { get; set; } = ArtStyle.Toddler;
    /// <summary>Set after a while with no input: things settle faster.</summary>
    public bool Quiet { get; set; }
    /// <summary>0 while playing, rising to 1 as the goodnight dims the scene and puts things to sleep.</summary>
    public double Night { get; set; }

    /// <summary>Things that are full members of the scene (not counting ones fading out).</summary>
    public int LiveThingCount => _live.Count(e => e.IsPersistent && !e.IsRetiring);

    public long NextId() => _nextId++;

    /// <summary>Raised when something is put on screen (a thing, a letter, a word or an effect), for the play
    /// timeline. Raised on the caller's thread, which is the UI thread in the toy.</summary>
    public event Action<Entity>? Added;

    /// <summary>Raised when <see cref="SetScene"/> moves the world to a different scene, for the play timeline.</summary>
    public event Action<Scene>? SceneChanged;

    public Entity Add(Entity entity)
    {
        _live.Add(entity);
        if (entity.IsPersistent) Dirty = true;
        Added?.Invoke(entity);
        return entity;
    }

    /// <summary>Puts <paramref name="next"/> where <paramref name="old"/> was: a thing that has grown into what it
    /// becomes. The old one goes at once, the new one counts as just born, so it is drawn afresh and the cap pushes it
    /// out last.</summary>
    public Entity Replace(Entity old, Entity next)
    {
        _live.Remove(old);
        Add(next);
        UpdateAwake();
        return next;
    }

    public void Tick(double dt)
    {
        Time += dt;
        _live.RemoveAll(e => e.Age(Time) > e.Lifetime);

        var settle = dt / Math.Max(0.1, Limits.SettleSeconds) * (Quiet ? QuietSettleFactor : 1);
        foreach (var e in _live)
            if (e.IsPersistent && e.Energy > 0)
                e.Energy = Math.Max(0, e.Energy - settle);

        // Oldest first; _live is in insertion order, which is birth order, so the newest is never pushed out.
        var things = LiveThingCount;
        for (var i = 0; i < _live.Count && things > Math.Max(1, Limits.LiveThings); i++)
        {
            if (!_live[i].IsPersistent || _live[i].IsRetiring) continue;
            _live[i].RetiredAt = Time;
            things--;
            Dirty = true;
        }

        var baked = false;
        for (var i = 0; i < _live.Count;)
        {
            if (_live[i].RetiredAt is not { } at || Time - at < RetireSeconds) { i++; continue; }
            _live[i].Awake = false;
            _baked.Add(_live[i]);
            _live.RemoveAt(i);
            baked = true;
        }
        if (_baked.Count > MaxBaked)
        {
            _baked.RemoveRange(0, _baked.Count - MaxBaked);
            BakedGeneration++;
        }
        if (baked) Dirty = true;

        UpdateAwake();
    }

    /// <summary>How far past a thing's drawn edge a finger still counts as on it, in short sides: about 3 mm on a phone,
    /// for small, wobbly fingers.</summary>
    public const double TouchPadding = 0.05;
    /// <summary>The least reach a touch has, in short sides, however small the thing is drawn.</summary>
    public const double MinTouchReach = 0.08;

    /// <summary>Wakes every thing a finger at (<paramref name="x"/>, <paramref name="y"/>) lands on: within its drawn body
    /// (<see cref="ThingSize"/>, in the current <see cref="Style"/>) and <see cref="TouchPadding"/>, on a screen
    /// <paramref name="aspect"/> wide over high.</summary>
    /// <returns>The thing the finger is nearest the middle of, or null when it landed on none.</returns>
    public Entity? Touch(double x, double y, double aspect)
    {
        Entity? nearest = null;
        var nearestShare = double.MaxValue;
        foreach (var e in _live)
        {
            if (!e.IsPersistent || e.IsRetiring) continue;
            var reach = Math.Max(ThingSize.BodyRadius(e, Style) + TouchPadding, MinTouchReach);
            var distance = ThingSize.DistanceToBody(e, x, y, aspect, Style);
            if (distance > reach) continue;
            Wake(e);
            if (distance / reach < nearestShare) (nearest, nearestShare) = (e, distance / reach);
        }
        return nearest;
    }

    /// <summary>Wakes one thing, so it moves again and counts as the most recent.</summary>
    public void Wake(Entity e)
    {
        e.Energy = 1;
        e.Woken = Time;
        UpdateAwake();
    }

    /// <summary>The thing nearest (<paramref name="x"/>, <paramref name="y"/>) within <paramref name="radius"/>,
    /// preferring one made from <paramref name="prefer"/> anywhere in that radius; null when nothing is that close.</summary>
    public Entity? Nearest(double x, double y, double radius, Recipe? prefer = null)
    {
        Entity? best = null, bestPreferred = null;
        double bestD = double.MaxValue, bestPreferredD = double.MaxValue;
        foreach (var e in _live)
        {
            if (!e.IsPersistent || e.IsRetiring) continue;
            var dx = e.X - x;
            var dy = e.Y - y;
            var d = (dx * dx) + (dy * dy);
            if (d > radius * radius) continue;
            if (d < bestD) (best, bestD) = (e, d);
            if (prefer is not null && e.Recipe == prefer && d < bestPreferredD) (bestPreferred, bestPreferredD) = (e, d);
        }
        return bestPreferred ?? best;
    }

    /// <summary>Moves the world to <paramref name="scene"/>; the old one fades out over a while.</summary>
    public void SetScene(Scene scene)
    {
        if (scene == Scene) return;
        PreviousScene = Scene;
        Scene = scene;
        SceneChangedAt = Time;
        Dirty = true;
        SceneChanged?.Invoke(scene);
    }

    public void MarkSaved() => Dirty = false;

    public void Load(double time, IEnumerable<Entity> live, IEnumerable<Entity> baked,
        IEnumerable<(int Slot, Recipe Recipe, double At)>? families = null, Scene? scene = null)
    {
        Families.Load(families ?? []);
        (Scene, PreviousScene, SceneChangedAt) = (scene ?? Scene.Default, null, double.NegativeInfinity);
        _live.Clear();
        _baked.Clear();
        Time = time;
        _live.AddRange(live);
        _baked.AddRange(baked);
        _nextId = _live.Concat(_baked).Select(e => e.Id).DefaultIfEmpty(0).Max() + 1;
        BakedGeneration++;
        Dirty = false;
        UpdateAwake();
    }

    public void Clear()
    {
        Families.Reset();
        SetScene(Scene.Default);
        _live.Clear();
        _baked.Clear();
        BakedGeneration++;
        Dirty = true;
    }

    /// <summary>Only the few most recently woken things move; the goodnight lets them fall asleep one by one.</summary>
    private void UpdateAwake()
    {
        var allowed = Night >= 1 ? 0 : (int)Math.Ceiling(Limits.Moving * (1 - Night));
        _awake.Clear();
        foreach (var e in _live)
        {
            if (!e.IsPersistent) continue;
            e.Awake = false;
            if (!e.IsRetiring && e.Energy > 0) _awake.Add(e);
        }
        _awake.Sort((a, b) => b.Woken.CompareTo(a.Woken) is var c && c != 0 ? c : b.Id.CompareTo(a.Id));
        for (var i = 0; i < Math.Min(allowed, _awake.Count); i++) _awake[i].Awake = true;
    }
}
