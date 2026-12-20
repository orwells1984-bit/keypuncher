namespace Keypuncher.Core;

public enum TouchKind
{
    /// <summary>A finger that starts something new: answer it fully.</summary>
    Tap,
    /// <summary>A new touch hard on the heels of the last one: answer it, but softly, as a held key repeats softly.</summary>
    Repeat,
    /// <summary>One more finger of a hand that has already been answered.</summary>
    Joined,
}

/// <summary>What a finger landing on the screen was: its kind, and for a joined finger how many fingers its hand
/// has put down so far (1 for a tap or a repeat).</summary>
public readonly record struct TouchDown(TouchKind Kind, int Fingers);

/// <summary>
/// Turns raw touches into what the child did, as <see cref="MashGrouper"/> does for keys. The first finger answers at
/// once, so a tap costs no latency. Fingers that land within <see cref="JoinSeconds"/> and <see cref="JoinReach"/> of
/// it are the same hand: a slap or a palm is one answer, not one per finger (under 12 months most touches are a whole
/// hand; on the phone on 2026-12-20, 80% of a child's touches were three fingers or more). A finger resting on the
/// glass is never part of a later touch, so a hand left on the screen does not turn every tap after it into a slap.
/// A finger that slides leaves a trail point every <see cref="TrailStep"/> once it has moved past
/// <see cref="TrailSlop"/>. Distances are in short sides of the screen; times in world seconds.
/// </summary>
public sealed class TouchGrouper
{
    /// <summary>Fingers landing this soon after a hand's first finger are part of that hand.</summary>
    public const double JoinSeconds = 0.1;
    /// <summary>And this close to it, in short sides: a spread hand on a phone; two hands far apart are two touches.</summary>
    public const double JoinReach = 0.45;
    /// <summary>A new touch this soon after the last one is a <see cref="TouchKind.Repeat"/>, answered softly.</summary>
    public const double RepeatSeconds = 0.3;
    /// <summary>A finger must slide this far before it counts as a stroke rather than a wobbly tap.</summary>
    public const double TrailSlop = 0.04;
    /// <summary>A stroke leaves a trail point every this far.</summary>
    public const double TrailStep = 0.07;

    private sealed class Contact
    {
        public double DownX, DownY, TrailX, TrailY;
        public bool Leads, Stroking;
    }

    private readonly Dictionary<long, Contact> _contacts = [];
    private double _handAt = double.NegativeInfinity;
    private double _handX, _handY;
    private int _handFingers;

    /// <summary>A finger landed at (<paramref name="x"/>, <paramref name="y"/>), 0..1 of a screen <paramref name="aspect"/>
    /// wide over high, at <paramref name="now"/>.</summary>
    public TouchDown Down(long id, double x, double y, double aspect, double now)
    {
        var (sx, sy) = ThingSize.ShortSide(aspect);
        var contact = new Contact { DownX = x, DownY = y, TrailX = x, TrailY = y };
        _contacts[id] = contact;
        var near = Math.Sqrt(Math.Pow((x - _handX) / sx, 2) + Math.Pow((y - _handY) / sy, 2)) <= JoinReach;
        if (now - _handAt <= JoinSeconds && near)
        {
            _handFingers++;
            return new TouchDown(TouchKind.Joined, _handFingers);
        }
        var repeat = now - _handAt <= RepeatSeconds;
        (_handAt, _handX, _handY, _handFingers) = (now, x, y, 1);
        contact.Leads = true;
        return new TouchDown(repeat ? TouchKind.Repeat : TouchKind.Tap, 1);
    }

    /// <summary>A finger moved. Returns where a trail point goes, or null: only a hand's first finger leaves a trail, so
    /// a palm dragged across the glass leaves one line, not five.</summary>
    public (double X, double Y)? Move(long id, double x, double y, double aspect)
    {
        if (!_contacts.TryGetValue(id, out var c) || !c.Leads) return null;
        var (sx, sy) = ThingSize.ShortSide(aspect);
        double From(double fx, double fy) => Math.Sqrt(Math.Pow((x - fx) / sx, 2) + Math.Pow((y - fy) / sy, 2));
        if (!c.Stroking)
        {
            if (From(c.DownX, c.DownY) < TrailSlop) return null;
            c.Stroking = true;
        }
        if (From(c.TrailX, c.TrailY) < TrailStep) return null;
        (c.TrailX, c.TrailY) = (x, y);
        return (x, y);
    }

    /// <summary>A finger lifted, slid off the screen or was taken by the system.</summary>
    public void Up(long id) => _contacts.Remove(id);

    /// <summary>Forgets every finger, e.g. when the page changes and lifts may have gone to the old one.</summary>
    public void Reset()
    {
        _contacts.Clear();
        _handAt = double.NegativeInfinity;
        _handFingers = 0;
    }
}
